using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace StarterApp.ServiceDefaults.Payloads;

public sealed partial class JsonPayloadRedactor : IPayloadRedactor
{
    private const string Mask = "***REDACTED***";
    private readonly HashSet<string> _sensitiveNames;
    private readonly HashSet<string> _keptNames;

    public JsonPayloadRedactor(IOptions<PayloadCaptureOptions> options)
    {
        _sensitiveNames = options.Value.SensitivePropertyNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(NormalizeName)
            .Where(name => name.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _keptNames = options.Value.LogKeptFieldNames
            .Select(NormalizeName)
            .Where(name => name.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public string Redact(string payload, string? contentType = null)
    {
        if (string.IsNullOrEmpty(payload))
            return payload;

        if (IsJsonContent(contentType) || LooksLikeJson(payload))
        {
            // JSON that cannot be screened is kept in the archive, but in logs it is never passed through with only the emails masked.
            return RedactJson(payload) ?? "[invalid JSON payload suppressed]";
        }

        // Free text has no property names to screen, so a password or token in it would reach the log with only the emails masked.
        return SuppressUnscreenable(payload, contentType);
    }

    private static string SuppressUnscreenable(string payload, string? contentType)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(payload);
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        var mediaType = string.IsNullOrWhiteSpace(contentType) ? "unknown content type" : contentType.Split(';', 2)[0].Trim();
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[{mediaType} payload suppressed, {bytes.Length} bytes, sha256={hash}]");
    }

    // One pass and no tree: a tree of a body of small values is a hundred times the body. Null when it is no JSON, or names a property twice, so that what was screened may not be what another reader finds.
    private string? RedactJson(string payload)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(payload);
        try
        {
            using (JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false }))
            {
            }

            var written = new System.Buffers.ArrayBufferWriter<byte>(bytes.Length);
            using (var writer = new Utf8JsonWriter(written))
            {
                var json = new Utf8JsonReader(bytes);
                while (json.Read())
                {
                    if (json.TokenType == JsonTokenType.PropertyName)
                    {
                        var name = json.GetString()!;
                        writer.WritePropertyName(name);
                        if (IsKept(name))
                            continue;
                        json.Read();
                        json.Skip();
                        writer.WriteStringValue(Mask);
                    }
                    else
                    {
                        Copy(json, writer);
                    }
                }
            }

            return System.Text.Encoding.UTF8.GetString(written.WrittenSpan);
        }
        // Half a surrogate pair cannot be written as text.
        catch (Exception unreadable) when (unreadable is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static void Copy(in Utf8JsonReader json, Utf8JsonWriter writer)
    {
        switch (json.TokenType)
        {
            case JsonTokenType.StartObject:
                writer.WriteStartObject();
                break;
            case JsonTokenType.EndObject:
                writer.WriteEndObject();
                break;
            case JsonTokenType.StartArray:
                writer.WriteStartArray();
                break;
            case JsonTokenType.EndArray:
                writer.WriteEndArray();
                break;
            case JsonTokenType.String:
                writer.WriteStringValue(RedactText(json.GetString()!));
                break;
            default:
                writer.WriteRawValue(json.ValueSpan, skipInputValidation: true);
                break;
        }
    }

    // A field reaches the log only when it is on the kept list and matches no sensitive name.
    private bool IsKept(string propertyName) =>
        _keptNames.Contains(NormalizeName(propertyName)) && !IsSensitivePropertyName(propertyName);

    private bool IsSensitivePropertyName(string propertyName)
    {
        var normalizedPropertyName = NormalizeName(propertyName);
        return _sensitiveNames.Any(sensitiveName =>
            normalizedPropertyName.Equals(sensitiveName, StringComparison.OrdinalIgnoreCase) ||
            normalizedPropertyName.Contains(sensitiveName, StringComparison.OrdinalIgnoreCase));
    }

    private static string RedactText(string value)
    {
        return EmailRegex().Replace(value, Mask);
    }

    internal static bool ContainsRedactableValue(string value)
    {
        return !string.IsNullOrEmpty(value) && EmailRegex().IsMatch(value);
    }

    private static string NormalizeName(string name)
    {
        return new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }

    private static bool IsJsonContent(string? contentType)
    {
        return contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool LooksLikeJson(string payload)
    {
        var trimmed = payload.TrimStart();
        return trimmed.StartsWith('{') || trimmed.StartsWith('[');
    }

    [GeneratedRegex(@"[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();
}
