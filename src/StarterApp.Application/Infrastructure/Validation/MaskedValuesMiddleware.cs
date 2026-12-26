using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Metadata;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Application.Infrastructure.Validation;

// A form that shows a number masked, sent back as it stands, would write the mask over the number, and the number is then nowhere. No command takes one, whatever its page does.
public sealed partial class MaskedValuesMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var body = context.GetEndpoint()?.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType;
        var field = body is not null && typeof(ICommand).IsAssignableFrom(body) && context.Request.HasJsonContentType() ? await MaskedFieldAsync(context.Request, context.RequestAborted) : null;
        if (field is null)
            await next(context);
        else
            await Results.ValidationProblem(new Dictionary<string, string[]> { [field] = ["This is a mask and not the value itself. Give the whole value."] }).ExecuteAsync(context);
    }

    // The masks of the logs and the archive, in any field. An ending behind stars or dots ("***782") in any field, and in one named for a tax number whatever holds a star or a dot.
    public static bool IsAMask(string field, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var text = value.Trim();
        return text is PayloadSecretMasker.TaxNumberMask or PayloadSecretMasker.Mask
            || (text.Length <= 64 && EndingBehindAMask().IsMatch(text))
            || (PayloadSecretMasker.IsTaxNumberName(field) && text.IndexOfAny(['*', '\u2022', '\u25CF', '\u2026']) >= 0)
            || (PayloadSecretMasker.IsTaxNumberName(field) && CrossedOut().IsMatch(text));
    }

    private static async Task<string?> MaskedFieldAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        request.EnableBuffering();
        try
        {
            using var document = await EnumNamesMiddleware.ParseAsync(request, cancellationToken);
            return MaskedField(document.RootElement, string.Empty, string.Empty);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Not JSON, or not text: the framework answers.
            return null;
        }
        finally
        {
            request.Body.Position = 0;
        }
    }

    private static string? MaskedField(JsonElement node, string name, string path) => node.ValueKind switch
    {
        JsonValueKind.String when IsAMask(name, node.GetString()!) => path,
        JsonValueKind.Object => node.EnumerateObject().Select(member => MaskedField(member.Value, member.Name, path.Length == 0 ? member.Name : $"{path}.{member.Name}")).FirstOrDefault(found => found is not null),
        JsonValueKind.Array => node.EnumerateArray().Select((item, index) => MaskedField(item, name, $"{path}[{index}]")).FirstOrDefault(found => found is not null),
        _ => null,
    };

    [GeneratedRegex(@"^[*\u2022\u25CF][*\u2022\u25CF\s\-]*[0-9]{2,4}\z", RegexOptions.NonBacktracking)]
    private static partial Regex EndingBehindAMask();

    [GeneratedRegex(@"^[xX#][xX#\s\-]*[0-9]{0,4}\z", RegexOptions.NonBacktracking)]
    private static partial Regex CrossedOut();
}
