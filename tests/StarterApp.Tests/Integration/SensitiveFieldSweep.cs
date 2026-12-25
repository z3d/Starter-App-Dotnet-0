using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Dapper;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Serilog.Core;

namespace StarterApp.Tests.Integration;

/// <summary>
/// Finds every route whose body takes a named field, posts made-up values to it in ways that are taken, refused and unreadable, and looks for
/// them where a request leaves something behind.
/// </summary>
public static class SensitiveFieldSweep
{
    public static IReadOnlyList<string> RoutesTaking(IServiceProvider services, string property) =>
        services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items
            .SelectMany(group => group.Items)
            .Where(route => route.ParameterDescriptions.Any(parameter => parameter.Source == BindingSource.Body && Takes(parameter.Type, property, [])))
            .Select(route => $"{route.HttpMethod} /{Regex.Replace(route.RelativePath!, @":[^}]+\}", "}").TrimEnd('/')}")
            .Order(StringComparer.Ordinal)
            .ToList();

    // good: a body the route takes, holding `mark` where the field's value goes. Each post puts a value of its own there.
    public static async Task<IReadOnlyList<string>> PostAsync(HttpClient client, string method, string path, string property, string good, string mark, int from)
    {
        var name = $"\"{char.ToLowerInvariant(property[0])}{property[1..]}\"";
        Assert.Contains(name, good, StringComparison.Ordinal);
        var values = new List<string>();
        foreach (var (body, type) in new[]
        {
            (good, "application/json"),
            (good.Replace(name, name.ToUpperInvariant(), StringComparison.Ordinal), "application/json"),
            (good.Replace(mark, $"{mark}{new string('9', 300)}", StringComparison.Ordinal), "application/json"),
            (good[..(good.IndexOf(mark, StringComparison.Ordinal) + mark.Length)], "application/json"),
            ("value " + good, "text/plain"),
        })
        {
            values.Add(string.Create(CultureInfo.InvariantCulture, $"7060{10_000 + from + values.Count}"));
            using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = new StringContent(body.Replace(mark, values[^1], StringComparison.Ordinal), Encoding.UTF8, type) };
            request.Headers.Add("Idempotency-Key", $"sweep-{values[^1]}");
            using var response = await client.SendAsync(request);
            Assert.True(values.Count > 1 || response.IsSuccessStatusCode, $"{method} {path} does not take the body the test says it does: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }

        return values;
    }

    // Every column of every table, as text and as the bytes of it; an event waits in a table too.
    public static async Task<IReadOnlyList<string>> TablesHoldingAsync(string connectionString, string value)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        var tables = await connection.QueryAsync<string>("""
            SELECT format('%I.%I', table_schema, table_name) FROM information_schema.tables
            WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')
            """);
        var holding = new List<string>();
        foreach (var table in tables)
            if (await connection.ExecuteScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM {table} t WHERE t::text LIKE @Text OR t::text LIKE @Bytes)", new { Text = $"%{value}%", Bytes = $"%{Convert.ToHexStringLower(Encoding.UTF8.GetBytes(value))}%" }))
                holding.Add(table);
        return holding;
    }

    private static bool Takes(Type? type, string property, HashSet<Type> seen)
    {
        if (type is null || !seen.Add(type))
            return false;
        if (type.IsArray || type.IsGenericType)
            return (type.IsArray ? [type.GetElementType()!] : type.GenericTypeArguments).Any(part => Takes(part, property, seen));
        return type.Namespace?.StartsWith("StarterApp.", StringComparison.Ordinal) == true
            && type.GetProperties().Any(p => p.Name.Contains(property, StringComparison.OrdinalIgnoreCase) || Takes(p.PropertyType, property, seen));
    }

    // Registered as a sink of the API's own pipeline, so it holds what production would have written, masking and all.
    public sealed class Log : ILogEventSink
    {
        private readonly ConcurrentQueue<string> _lines = [];

        public IReadOnlyCollection<string> Lines => _lines;

        public void Emit(LogEvent logEvent) =>
            _lines.Enqueue($"{logEvent.RenderMessage(CultureInfo.InvariantCulture)} {string.Join(' ', logEvent.Properties.Select(p => $"{p.Key}={p.Value}"))} {logEvent.Exception}");
    }
}
