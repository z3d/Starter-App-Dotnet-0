using System.Collections;
using System.Text;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace StarterApp.Tests.Integration;

// PostgreSQL keeps no NUL in text. One pasted into a search or a name is a mistake in what was sent, so it is a 400 wherever the API takes
// text: every query, path and header text, and every text in a body, one at a time with the rest of the request as it should be.
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class NulCharacterTests : IAsyncLifetime
{
    private const string Nul = "a\0b";

    // The same body with nothing wrong in it. If its values are refused, so is every one after it, whatever it holds.
    private const string Unspoiled = "body as it should be";

    // The routes that keep no text in the database, so need not refuse one, each with why. They still do not answer 500.
    private static readonly Dictionary<string, string> KeepNoText = new(StringComparer.Ordinal)
    {
        ["POST /api/v1/assistant/turns"] = "What is said to the assistant goes to the model and is not kept.",
        ["POST /api/v1/client-events"] = "What a browser says went wrong is cleaned and logged, whatever is in it.",
    };

    private readonly ApiTestFixture _fixture;

    public NulCharacterTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task ANul_InAnyTextTheApiTakes_IsRefusedAsABadRequest()
    {
        var planted = await PlantAsync();
        var asked = new List<string>();
        var wrong = new List<string>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var routes = _fixture.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items.SelectMany(group => group.Items);
        foreach (var route in routes.Where(route => route.RelativePath!.StartsWith("api/", StringComparison.Ordinal)))
        {
            var name = $"{route.HttpMethod} /{Regex.Replace(route.RelativePath!, @":[^}]+\}", "}").TrimEnd('/')}";
            foreach (var (where, request) in Requests(route, IdFor(route, planted)))
            {
                using (request)
                using (var response = await _fixture.Client.SendAsync(request))
                {
                    if (KeepNoText.ContainsKey(name))
                    {
                        listed.Add(name);
                        if (response.StatusCode == HttpStatusCode.InternalServerError)
                            wrong.Add($"{name}: {where} answered 500");
                        continue;
                    }

                    if (where == Unspoiled)
                    {
                        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
                            wrong.Add($"{name}: {where} is refused, so give Sample what the route takes: {await response.Content.ReadAsStringAsync()}");
                        continue;
                    }

                    asked.Add($"{name}: {where}");
                    if (response.StatusCode != HttpStatusCode.BadRequest)
                        wrong.Add($"{name}: {where} answered {(int)response.StatusCode}");
                }
            }
        }

        Assert.True(asked.Count > 5, "The sweep found almost no text to ask with:\n" + string.Join("\n", asked));
        Assert.True(wrong.Count == 0, "A NUL in text is a 400. Refuse it in the validator, or let PostgreSQL's refusal through to ResolveExceptionStatusCode:\n" + string.Join("\n", wrong));
        Assert.Empty(KeepNoText.Keys.Except(listed));
    }

    // A route by an id is asked about one that is there, or it answers 404 before it has read the text.
    private async Task<Dictionary<string, int>> PlantAsync()
    {
        using var customer = await _fixture.Client.PostAsJsonAsync("/api/v1/customers", new CreateCustomerCommand { Name = "Kim", Email = "kim@example.test" });
        using var product = await _fixture.Client.PostAsJsonAsync("/api/v1/products", new CreateProductCommand { Name = "Widget", Description = "One", Price = 1m, Currency = "AUD", Stock = 1 });
        return new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["customers"] = (await customer.Content.ReadFromJsonAsync<CustomerDto>())!.Id,
            ["products"] = (await product.Content.ReadFromJsonAsync<ProductDto>())!.Id,
        };
    }

    private static int IdFor(ApiDescription route, Dictionary<string, int> planted) =>
        planted.FirstOrDefault(record => route.RelativePath!.Contains($"/{record.Key}/", StringComparison.Ordinal), KeyValuePair.Create(string.Empty, 1)).Value;

    private static IEnumerable<(string Where, HttpRequestMessage Request)> Requests(ApiDescription route, int id)
    {
        var parameters = route.ParameterDescriptions.Where(parameter => parameter.Source != BindingSource.Body && parameter.Source != BindingSource.Services).ToList();
        var body = route.ParameterDescriptions.SingleOrDefault(parameter => parameter.Source == BindingSource.Body)?.Type;
        // One in a path is refused by the web server before any route is chosen; the test server throws in its place.
        foreach (var parameter in parameters.Where(parameter => parameter.Type == typeof(string) && parameter.Source != BindingSource.Path))
            yield return ($"{parameter.Source.DisplayName} {parameter.Name}", Request(route, id, parameters, parameter, body is null ? null : JsonSerializer.Serialize(Sample(body, id), Json)));

        if (body is null)
            yield break;
        var good = JsonSerializer.SerializeToNode(Sample(body, id), Json)!;
        if (Texts(good, []).Any())
            yield return (Unspoiled, Request(route, id, parameters, null, good.ToJsonString()));
        foreach (var path in Texts(good, []).ToList())
        {
            // Everything else in it is made anew: what the unspoiled one kept may be kept once, as an email address is.
            good = JsonSerializer.SerializeToNode(Sample(body, id), Json)!;
            var bad = good.DeepClone();
            var holder = path.Take(path.Count - 1).Aggregate(bad, (node, step) => step is int index ? node[index]! : node[(string)step]!);
            if (path[^1] is int last)
                holder[last] = Nul;
            else
                holder[(string)path[^1]] = Nul;
            yield return ($"body {string.Join('.', path)}", Request(route, id, parameters, null, bad.ToJsonString()));
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private static HttpRequestMessage Request(ApiDescription route, int id, List<ApiParameterDescription> parameters, ApiParameterDescription? holdsNul, string? body)
    {
        string Value(ApiParameterDescription parameter) => ReferenceEquals(parameter, holdsNul) ? Nul : Convert.ToString(Sample(parameter.Type, id), System.Globalization.CultureInfo.InvariantCulture)!;
        var path = route.RelativePath!;
        foreach (var parameter in parameters.Where(parameter => parameter.Source == BindingSource.Path))
            path = Regex.Replace(path, $@"\{{\*{{0,2}}{Regex.Escape(parameter.Name)}(:[^}}]*)?\}}", Uri.EscapeDataString(Value(parameter)));
        var query = parameters.Where(parameter => parameter.Source == BindingSource.Query && (parameter.IsRequired || ReferenceEquals(parameter, holdsNul)))
            .Select(parameter => $"{parameter.Name}={Uri.EscapeDataString(Value(parameter))}");
        var request = new HttpRequestMessage(new HttpMethod(route.HttpMethod!), $"/{path}?{string.Join('&', query)}");
        // A header line cannot hold a NUL, so the key is asked for with the nearest thing one can hold.
        if (holdsNul?.Source == BindingSource.Header)
            request.Headers.TryAddWithoutValidation(holdsNul.Name, "a\u0001b");
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return request;
    }

    private static IEnumerable<IReadOnlyList<object>> Texts(System.Text.Json.Nodes.JsonNode? node, List<object> at) => node switch
    {
        System.Text.Json.Nodes.JsonObject o => o.SelectMany(p => Texts(p.Value, [.. at, p.Key])),
        System.Text.Json.Nodes.JsonArray a => a.SelectMany((item, i) => Texts(item, [.. at, i])),
        System.Text.Json.Nodes.JsonValue v when v.GetValueKind() == JsonValueKind.String && IsText(v.GetValue<string>()) => [at],
        _ => [],
    };

    // An id, a date or an enum's name is written as text too, and is refused for what it is before anybody reads it.
    private static bool IsText(string value) => value is "text" or "AUD" || value.Contains('@', StringComparison.Ordinal);

    // Something a request of this type could hold, so that only the NUL is wrong with it. A whole number is the id of the record that is there.
    private static object? Sample(Type? type, int id, string name = "")
    {
        var bare = Nullable.GetUnderlyingType(type ?? typeof(string)) ?? type ?? typeof(string);
        if (bare == typeof(string))
            return name.Contains("Email", StringComparison.OrdinalIgnoreCase) ? $"{Guid.NewGuid():N}@example.test" : name.Contains("Currency", StringComparison.OrdinalIgnoreCase) ? "AUD" : name == "SeenVersion" ? "0" : "text";
        if (bare == typeof(Guid))
            return Guid.Parse("01900000-0000-7000-8000-000000000000");
        if (bare == typeof(DateOnly))
            return DateOnly.FromDateTime(DateTime.UtcNow);
        if (bare == typeof(DateTimeOffset))
            return DateTimeOffset.UtcNow;
        if (bare == typeof(bool))
            return true;
        if (bare.IsEnum)
            return Enum.GetValues(bare).GetValue(0);
        if (bare.IsPrimitive || bare == typeof(decimal))
            return Convert.ChangeType(id, bare, System.Globalization.CultureInfo.InvariantCulture);
        if (bare == typeof(JsonElement) || bare == typeof(object))
            return "text";
        if (bare != typeof(string) && bare.IsAssignableTo(typeof(IEnumerable)))
            return new[] { Sample(bare.IsArray ? bare.GetElementType() : bare.GenericTypeArguments.LastOrDefault(), id) };
        return bare.GetProperties().Where(p => p.CanWrite && p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is null)
            .ToDictionary(p => p.Name, p => Sample(p.PropertyType, id, p.Name));
    }
}
