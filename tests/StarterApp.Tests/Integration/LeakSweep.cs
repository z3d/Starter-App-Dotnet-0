using System.Globalization;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace StarterApp.Tests.Integration;

/// <summary>
/// Asks every read of the API, as one person, for a record that is another's: with nothing, with each text it searches by, and by the
/// record's own ids. A route added later is asked too, with nothing to write for it.
/// </summary>
public static class LeakSweep
{
    // Opened: what was answered about one of the planted ids. A balance or a date holds no name, and is that person's all the same.
    public sealed record Answers(IReadOnlyList<string> Asked, IReadOnlyList<string> Leaks, IReadOnlyList<string> Opened);

    // typed: the part of the name that is searched for, which an answer may repeat. hidden: the rest of it, never typed, so an answer that
    // holds it read the record. ids: those of what was planted, tried wherever a path or a query takes one.
    public static async Task<Answers> AskAsync(HttpClient client, IServiceProvider services, string typed, string hidden, params object[] ids)
    {
        var asked = new List<string>();
        var leaks = new List<string>();
        var opened = new List<string>();
        var reads = services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items
            .SelectMany(group => group.Items)
            .Where(route => route.HttpMethod == "GET" && route.RelativePath?.StartsWith("api/", StringComparison.Ordinal) == true)
            .OrderBy(route => route.RelativePath, StringComparer.Ordinal);

        foreach (var route in reads)
            foreach (var path in Paths(route, ids))
                foreach (var query in Queries(route, typed, ids))
                {
                    asked.Add($"GET /{path}{query}");
                    using var response = await client.GetAsync($"/{path}{query}");
                    var body = await response.Content.ReadAsStringAsync();
                    if (body.Contains(hidden, StringComparison.OrdinalIgnoreCase))
                        leaks.Add($"GET /{path}{query}");
                    if (response.IsSuccessStatusCode && !IsEmptyList(body) && ids.Any(id => $"/{path}/".Contains($"/{id}/", StringComparison.OrdinalIgnoreCase)))
                        opened.Add($"GET /{path}{query}");
                }

        return new Answers(asked, leaks, opened);
    }

    // "None" about somebody else's record is what is answered about one that is not there.
    private static bool IsEmptyList(string body)
    {
        try
        {
            using var answer = JsonDocument.Parse(body);
            var list = answer.RootElement.ValueKind == JsonValueKind.Object && answer.RootElement.TryGetProperty("data", out var data) ? data : answer.RootElement;
            return list.ValueKind == JsonValueKind.Array && list.GetArrayLength() == 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static IEnumerable<string> Paths(ApiDescription route, object[] ids)
    {
        IEnumerable<string> paths = [route.RelativePath!.TrimEnd('/')];
        foreach (var parameter in route.ParameterDescriptions.Where(parameter => parameter.Source == BindingSource.Path))
        {
            var values = Values(parameter.Type, ids, "Pending").ToList();
            paths = paths.SelectMany(path => values.Select(value => Regex.Replace(path, $@"\{{\*{{0,2}}{Regex.Escape(parameter.Name)}(:[^}}]*)?\}}", value, RegexOptions.IgnoreCase))).ToList();
        }

        // A hole left in a path would ask for nobody, and find nobody.
        Assert.DoesNotContain(paths, path => path.Contains('{', StringComparison.Ordinal));
        return paths;
    }

    // Whatever the read must have, then beside it one thing at a time: each text it takes, and each id.
    private static IEnumerable<string> Queries(ApiDescription route, string typed, object[] ids)
    {
        var parameters = route.ParameterDescriptions.Where(parameter => parameter.Source == BindingSource.Query).ToList();
        var needed = parameters.Where(parameter => parameter.IsRequired).ToDictionary(parameter => parameter.Name, parameter => Values(parameter.Type, ids, typed).First(), StringComparer.Ordinal);
        yield return Query(needed);
        foreach (var parameter in parameters)
            foreach (var value in Values(parameter.Type, ids, typed).Where(_ => IsTextOrId(parameter.Type, ids)))
                yield return Query(new Dictionary<string, string>(needed, StringComparer.Ordinal) { [parameter.Name] = value });
    }

    private static string Query(Dictionary<string, string> values) =>
        values.Count == 0 ? string.Empty : "?" + string.Join('&', values.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));

    private static bool IsTextOrId(Type? type, object[] ids) =>
        Bare(type) == typeof(string) || ids.Any(id => id.GetType() == Bare(type));

    private static Type Bare(Type? type) => type is null ? typeof(string) : Nullable.GetUnderlyingType(type) ?? type;

    private static IEnumerable<string> Values(Type? type, object[] ids, string text)
    {
        var bare = Bare(type);
        var planted = ids.Where(id => id.GetType() == bare).Select(id => Convert.ToString(id, CultureInfo.InvariantCulture)!).ToList();
        if (bare == typeof(string))
            return [text, .. planted];
        if (planted.Count > 0)
            return planted;
        if (bare == typeof(Guid))
            return ["01900000-0000-7000-8000-000000000000"];
        if (bare == typeof(DateOnly))
            return [DateOnly.FromDateTime(DateTime.UtcNow).ToString("O", CultureInfo.InvariantCulture)];
        if (bare == typeof(DateTime) || bare == typeof(DateTimeOffset))
            return [DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)];
        if (bare.IsEnum)
            return [Enum.GetNames(bare)[0]];
        return [bare == typeof(bool) ? "true" : "1"];
    }
}
