using System.Text.Json;
using System.Text.RegularExpressions;

namespace StarterApp.ServiceDefaults.Payloads;

public static partial class PayloadEntityReferenceExtractor
{
    private static readonly HashSet<string> IgnoredIdentifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "connectionId",
        "correlationId",
        "messageId",
        "operationId",
        "parentId",
        "requestId",
        "spanId",
        "traceId"
    };

    public const int DefaultMaxEntityReferences = 64;

    public static IReadOnlyList<PayloadEntityReference> Extract(PayloadCaptureRequest request, int maxReferences, out bool truncated)
    {
        return Extract(request, maxReferences, PayloadCaptureOptions.DefaultSensitivePropertyNames, out truncated);
    }

    public static IReadOnlyList<PayloadEntityReference> Extract(
        PayloadCaptureRequest request,
        int maxReferences,
        IReadOnlyCollection<string> sensitivePropertyNames,
        out bool truncated)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxReferences);
        ArgumentNullException.ThrowIfNull(sensitivePropertyNames);

        // References become blob path segments and show up in logs, so sensitive names are screened out here too.
        var sensitiveTokens = sensitivePropertyNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(NormalizePropertyName)
            .Where(name => name.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

        var references = new Dictionary<string, PayloadEntityReference>(StringComparer.OrdinalIgnoreCase);
        var contextEntityType = InferRootEntityType(request.Operation, request.Metadata);

        // The caller controls the route path, and it is captured before routing. Without this screen a value the JSON masking hides would be published anyway.
        foreach (var reference in request.EntityReferences)
            AddReference(reference.EntityType, reference.EntityId, sensitiveTokens, references);

        AddRouteReference(request.Operation, request.Metadata, sensitiveTokens, references);

        foreach (var metadata in request.Metadata)
            AddReferenceFromName(metadata.Key, metadata.Value, contextEntityType, sensitiveTokens, references);

        AddJsonReferences(request.Payload, request.ContentType, contextEntityType, sensitiveTokens, references);

        var ordered = references.Values
            .OrderBy(reference => reference.EntityType, StringComparer.Ordinal)
            .ThenBy(reference => reference.EntityId, StringComparer.Ordinal)
            .ToList();

        // Caps the fan-out from a body stuffed with different *Id properties.
        truncated = ordered.Count > maxReferences;
        return truncated ? ordered.Take(maxReferences).ToList() : ordered;
    }

    private static void AddJsonReferences(
        string payload,
        string? contentType,
        string? contextEntityType,
        HashSet<string> sensitiveTokens,
        Dictionary<string, PayloadEntityReference> references)
    {
        if (string.IsNullOrWhiteSpace(payload) || !LooksLikeJson(payload, contentType))
            return;

        try
        {
            // As bytes: a text with half a surrogate pair, where the capture cut one, is refused as text and the whole record with it.
            using var document = JsonDocument.Parse(System.Text.Encoding.UTF8.GetBytes(payload));
            AddJsonElementReferences(document.RootElement, contextEntityType, sensitiveTokens, references);
        }
        catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException)
        {
            // Payload capture should not fail because one body was not valid JSON.
        }
    }

    private static void AddJsonElementReferences(
        JsonElement element,
        string? contextEntityType,
        HashSet<string> sensitiveTokens,
        Dictionary<string, PayloadEntityReference> references)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (IsSensitivePropertyName(property.Name, sensitiveTokens))
                        continue;

                    AddReferenceFromJsonProperty(property.Name, property.Value, contextEntityType, sensitiveTokens, references);
                    AddJsonElementReferences(property.Value, contextEntityType, sensitiveTokens, references);
                }

                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    AddJsonElementReferences(item, contextEntityType, sensitiveTokens, references);
                break;
        }
    }

    private static void AddReferenceFromJsonProperty(
        string propertyName,
        JsonElement value,
        string? contextEntityType,
        HashSet<string> sensitiveTokens,
        Dictionary<string, PayloadEntityReference> references)
    {
        if (!TryGetScalarValue(value, out var scalarValue))
            return;

        AddReferenceFromName(propertyName, scalarValue, contextEntityType, sensitiveTokens, references);
    }

    private static void AddReferenceFromName(
        string name,
        string value,
        string? contextEntityType,
        HashSet<string> sensitiveTokens,
        Dictionary<string, PayloadEntityReference> references)
    {
        if (IgnoredIdentifierNames.Contains(name) || IsSensitivePropertyName(name, sensitiveTokens))
            return;

        string? entityType = null;

        // Case-sensitive on purpose. Ignoring case would make paid, valid and bid look like Id properties.
        if (string.Equals(name, "id", StringComparison.OrdinalIgnoreCase))
        {
            entityType = contextEntityType;
        }
        else if (name.Length > 2 && name.EndsWith("Id", StringComparison.Ordinal))
        {
            entityType = name[..^2];
        }
        else if (name.Length > 3 && name.EndsWith("_id", StringComparison.Ordinal))
        {
            entityType = name[..^3];
        }

        if (string.IsNullOrWhiteSpace(entityType))
            return;

        AddReference(entityType, value, sensitiveTokens, references);
    }

    private static bool IsSensitivePropertyName(string name, HashSet<string> sensitiveTokens)
    {
        var normalized = NormalizePropertyName(name);
        return sensitiveTokens.Any(token => normalized.Contains(token, StringComparison.Ordinal));
    }

    private static string NormalizePropertyName(string name)
    {
        return new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    private static void AddRouteReference(
        string operation,
        IReadOnlyDictionary<string, string> metadata,
        HashSet<string> sensitiveTokens,
        Dictionary<string, PayloadEntityReference> references)
    {
        var pathSegments = SplitPath(ResolvePath(operation, metadata));

        for (var index = 0; index < pathSegments.Count - 1; index++)
        {
            var entitySegment = pathSegments[index];
            var idSegment = pathSegments[index + 1];
            if (!IsEntitySegment(entitySegment) || !IsLikelyIdentifier(idSegment))
                continue;

            AddReference(entitySegment, idSegment, sensitiveTokens, references);
        }
    }

    private static string? InferRootEntityType(string operation, IReadOnlyDictionary<string, string> metadata)
    {
        foreach (var segment in SplitPath(ResolvePath(operation, metadata)))
        {
            if (IsEntitySegment(segment))
                return NormalizeEntityType(segment);
        }

        return null;
    }

    private static string ResolvePath(string operation, IReadOnlyDictionary<string, string> metadata)
    {
        if (metadata.TryGetValue("path", out var metadataPath) && !string.IsNullOrWhiteSpace(metadataPath))
            return metadataPath;

        var operationParts = operation.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return operationParts.Length > 1 ? operationParts[1] : operation;
    }

    private static List<string> SplitPath(string path)
    {
        var pathOnly = path.Split('?', 2, StringSplitOptions.TrimEntries)[0];
        return pathOnly.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    private static bool LooksLikeJson(string payload, string? contentType)
    {
        if (!string.IsNullOrWhiteSpace(contentType) && contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
            return true;

        var trimmed = payload.TrimStart();
        return trimmed.StartsWith('{') || trimmed.StartsWith('[');
    }

    private static bool TryGetScalarValue(JsonElement value, out string scalarValue)
    {
        scalarValue = string.Empty;

        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                scalarValue = value.GetString() ?? string.Empty;
                return !string.IsNullOrWhiteSpace(scalarValue);

            case JsonValueKind.Number:
                scalarValue = value.GetRawText();
                return true;

            default:
                return false;
        }
    }

    private static bool IsEntitySegment(string segment)
    {
        return !string.IsNullOrWhiteSpace(segment) &&
            !string.Equals(segment, "api", StringComparison.OrdinalIgnoreCase) &&
            !IsVersionSegment(segment) &&
            !IsLikelyIdentifier(segment) &&
            !segment.Contains('{', StringComparison.Ordinal);
    }

    private static bool IsVersionSegment(string segment)
    {
        if (segment.Length < 2 || segment[0] is not ('v' or 'V'))
            return false;

        return segment[1..].All(char.IsDigit);
    }

    private static bool IsLikelyIdentifier(string segment)
    {
        return !string.IsNullOrWhiteSpace(segment) &&
            !segment.Contains('{', StringComparison.Ordinal) &&
            segment.Any(char.IsDigit);
    }

    // Every source passes through here, so this is the one screen nothing can skip.
    private static void AddReference(
        string entityType,
        string entityId,
        HashSet<string> sensitiveTokens,
        Dictionary<string, PayloadEntityReference> references)
    {
        // Screened on the raw value. NormalizeIdentifier strips the '@' and the spaces that would give away an email, a name or a phone number.
        if (!LooksLikeAnOpaqueId(entityId.Trim()))
            return;

        var normalizedEntityType = NormalizeEntityType(entityType);
        var normalizedEntityId = NormalizeIdentifier(entityId);
        if (string.IsNullOrWhiteSpace(normalizedEntityType) || string.IsNullOrWhiteSpace(normalizedEntityId))
            return;

        if (IsSensitivePropertyName(normalizedEntityType, sensitiveTokens))
            return;

        // A segment of only dots is a path traversal if the index is ever copied to a filesystem.
        if (normalizedEntityId.All(character => character == '.'))
            return;

        var key = $"{normalizedEntityType}:{normalizedEntityId}";
        references.TryAdd(key, new PayloadEntityReference(normalizedEntityType, normalizedEntityId));
    }

    private static bool LooksLikeAnOpaqueId(string value)
    {
        if (value.Length == 0 || value.Length > 128 || JsonPayloadRedactor.ContainsRedactableValue(value))
            return false;
        if (Guid.TryParse(value, out _) || UlidRegex().IsMatch(value))
            return true;

        return !value.Any(char.IsWhiteSpace) && !LongDigitRunRegex().IsMatch(value);
    }

    [GeneratedRegex("^[0-9A-HJKMNP-TV-Z]{26}$", RegexOptions.CultureInvariant)]
    private static partial Regex UlidRegex();

    [GeneratedRegex(@"\d{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex LongDigitRunRegex();

    private static string NormalizeEntityType(string value)
    {
        var normalized = NormalizeIdentifier(value).ToLowerInvariant();
        if (normalized.EndsWith("ies", StringComparison.Ordinal) && normalized.Length > 3)
            return normalized[..^3] + "y";

        if (normalized.EndsWith('s') && normalized.Length > 1)
            return normalized[..^1];

        return normalized;
    }

    private static string NormalizeIdentifier(string value)
    {
        var chars = value.Trim()
            .Where(character => char.IsLetterOrDigit(character) || character is '-' or '_' or '.')
            .Take(128)
            .ToArray();

        return chars.Length == 0 ? string.Empty : new string(chars);
    }
}
