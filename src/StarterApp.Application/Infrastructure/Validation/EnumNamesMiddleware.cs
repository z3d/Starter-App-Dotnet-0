using System.Collections;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;

namespace StarterApp.Application.Infrastructure.Validation;

// Minimal API binds an enum with Enum.TryParse or JsonStringEnumConverter, and both take a number or a comma list, OR'd into one value, before any validator sees it.
public sealed class EnumNamesMiddleware(RequestDelegate next)
{
    private const int Deepest = 16;

    private static readonly ConcurrentDictionary<MethodInfo, BoundEnum[]> BoundEnums = new();

    private enum Source
    {
        Unsaid,
        Route,
        Query,
        Header,
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        var refused = endpoint?.Metadata.GetMetadata<MethodInfo>() is { } handler ? BoundRefusal(context.Request, endpoint as RouteEndpoint, handler) : null;
        if (refused is null && endpoint?.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType is { } body && context.Request.HasJsonContentType())
            refused = await BodyRefusalAsync(context.Request, body, context.RequestAborted);

        if (refused is { } refusal)
            await Results.ValidationProblem(new Dictionary<string, string[]> { [refusal.Field] = [GiveOneOf(refusal.Enum)] }).ExecuteAsync(context);
        else
            await next(context);
    }

    public static bool TryReadName<TEnum>(string? value, out TEnum result)
        where TEnum : struct, Enum
    {
        result = default;
        return IsName(typeof(TEnum), value) && Enum.TryParse(value, ignoreCase: true, out result);
    }

    private static (string Field, Type Enum)? BoundRefusal(HttpRequest request, RouteEndpoint? route, MethodInfo handler)
    {
        foreach (var bound in BoundEnums.GetOrAdd(handler, EnumParameters))
        {
            var fromRoute = bound.From == Source.Route || (bound.From == Source.Unsaid && route?.RoutePattern.GetParameter(bound.Name) is not null);
            var values = fromRoute ? new StringValues(request.RouteValues[bound.Name]?.ToString())
                : bound.From == Source.Header ? request.Headers[bound.Name]
                : request.Query[bound.Name];
            if (values.Any(value => value is not null && !IsName(bound.Enum, value)))
                return (bound.Name, bound.Enum);
        }

        return null;
    }

    private static BoundEnum[] EnumParameters(MethodInfo handler) =>
        [.. handler.GetParameters()
            .Where(p => p.GetCustomAttribute<FromBodyAttribute>() is null && p.GetCustomAttribute<FromFormAttribute>() is null)
            .Select(p => (Parameter: p, Enum: EnumOf(ElementOf(p.ParameterType) ?? p.ParameterType)))
            .Where(p => p.Enum is not null)
            .Select(p => BoundFrom(p.Parameter, p.Enum!))];

    private static BoundEnum BoundFrom(ParameterInfo parameter, Type enumType) =>
        parameter.GetCustomAttribute<FromHeaderAttribute>() is { } header ? new(header.Name ?? parameter.Name!, enumType, Source.Header)
        : parameter.GetCustomAttribute<FromRouteAttribute>() is { } route ? new(route.Name ?? parameter.Name!, enumType, Source.Route)
        : parameter.GetCustomAttribute<FromQueryAttribute>() is { } query ? new(query.Name ?? parameter.Name!, enumType, Source.Query)
        : new(parameter.Name!, enumType, Source.Unsaid);

    private static async Task<(string Field, Type Enum)?> BodyRefusalAsync(HttpRequest request, Type body, CancellationToken cancellationToken)
    {
        request.EnableBuffering();
        try
        {
            using var document = await ParseAsync(request, cancellationToken);
            return Refusal(document.RootElement, body, string.Empty, 0);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Not JSON, text that is no text (a lone surrogate, a byte outside UTF-8), or a charset .NET cannot read: the framework answers.
            return null;
        }
        finally
        {
            request.Body.Position = 0;
        }
    }

    // The binder transcodes a body that is not UTF-8, so the check reads it the same way.
    internal static async Task<JsonDocument> ParseAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var charset = request.GetTypedHeaders().ContentType?.Charset.Value?.Trim('"');
        if (string.IsNullOrEmpty(charset) || Encoding.GetEncoding(charset) is not { CodePage: not 65001 } encoding)
            return await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);

        await using var transcoded = Encoding.CreateTranscodingStream(request.Body, encoding, Encoding.UTF8, leaveOpen: true);
        return await JsonDocument.ParseAsync(transcoded, cancellationToken: cancellationToken);
    }

    private static (string Field, Type Enum)? Refusal(JsonElement node, Type type, string path, int depth)
    {
        if (node.ValueKind == JsonValueKind.Null || depth > Deepest)
            return null;
        if (EnumOf(type) is { } enumType)
            return node.ValueKind == JsonValueKind.String && IsName(enumType, node.GetString()) ? null : (path, enumType);
        if (node.ValueKind == JsonValueKind.Array && ElementOf(type) is { } element)
            return node.EnumerateArray().Select((item, index) => Refusal(item, element, $"{path}[{index}]", depth + 1)).FirstOrDefault(refusal => refusal is not null);
        if (node.ValueKind != JsonValueKind.Object || type == typeof(string) || !type.IsClass)
            return null;

        // A key may be repeated, in any case, and the binder keeps the last: every one of them is checked.
        var members = node.EnumerateObject().ToLookup(member => member.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            foreach (var member in members[property.Name])
            {
                var field = path.Length == 0 ? member.Name : $"{path}.{member.Name}";
                if (Refusal(member.Value, property.PropertyType, field, depth + 1) is { } refusal)
                    return refusal;
            }
        }

        return null;
    }

    private static bool IsName(Type enumType, string? value) =>
        value is not null && Enum.GetNames(enumType).Contains(value, StringComparer.OrdinalIgnoreCase);

    private static string GiveOneOf(Type enumType) => $"Give one of: {string.Join(", ", Enum.GetNames(enumType))}.";

    private static Type? EnumOf(Type type) => (Nullable.GetUnderlyingType(type) ?? type) is { IsEnum: true } enumType ? enumType : null;

    private static Type? ElementOf(Type type) =>
        type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type)
            ? null
            : type.IsArray ? type.GetElementType() : type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];

    private sealed record BoundEnum(string Name, Type Enum, Source From);
}
