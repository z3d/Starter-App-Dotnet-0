using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Serilog.Core;

namespace StarterApp.Tests.Integration;

/// <summary>
/// A sensitive field's value is in no ordinary log line, no answer to somebody who may not see it, no event, and no table but those named. The
/// payload archive is left out on purpose: it exists to audit payloads and keeps every body in full, and who may read it is its safeguard.
/// </summary>
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed class SensitiveFieldTests : IAsyncLifetime
{
    private const string Mark = "@@";

    // A derived project names its own here: an account number, a tax file number, a diagnosis.
    private static readonly SensitiveField[] Fields = [new("Email", "public.customers")];

    private readonly ApiTestFixture _fixture;
    private readonly SensitiveFieldSweep.Log _log = new();
    private readonly WebApplicationFactory<IApiMarker> _factory;

    public SensitiveFieldTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _factory = fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<ILogEventSink>(_log)));
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    // Every route that takes one of the fields, and a body it takes. A new route fails the test until it is here.
    private static Dictionary<string, (string Path, object Body)> Routes(int customerId) => new(StringComparer.Ordinal)
    {
        ["POST /api/v1/customers"] = ("/api/v1/customers", new { name = "Plantmarker", email = $"{Mark}@example.test" }),
        ["PUT /api/v1/customers/{id}"] = ($"/api/v1/customers/{customerId}", new { id = customerId, name = "Plantmarker", email = $"{Mark}@example.test" }),
    };

    [Fact]
    public async Task ASensitiveValue_IsNotLogged_NorShownToAnybodyElse_NorKeptWhereNobodySaid()
    {
        using var client = As(TestJwtIdentity.DefaultSubject);
        using var made = await client.PostAsJsonAsync("/api/v1/customers", new { name = "Kim", email = "kim@example.test" });
        var id = (await made.Content.ReadFromJsonAsync<CustomerDto>())!.Id;
        var routes = Routes(id);
        Assert.Equal(routes.Keys.Order(StringComparer.Ordinal), Fields.SelectMany(field => SensitiveFieldSweep.RoutesTaking(_factory.Services, field.Property)).Distinct().Order(StringComparer.Ordinal));

        using var stranger = As("another-person");
        var found = new List<string>();
        var posted = 0;
        foreach (var field in Fields)
        {
            var seenInItsTable = field.InClear.Length == 0;
            foreach (var route in SensitiveFieldSweep.RoutesTaking(_factory.Services, field.Property))
            {
                var values = await SensitiveFieldSweep.PostAsync(client, route.Split(' ')[0], routes[route].Path, field.Property, JsonSerializer.Serialize(routes[route].Body), Mark, posted);
                posted += values.Count;
                foreach (var value in values)
                {
                    var tables = await SensitiveFieldSweep.TablesHoldingAsync(_fixture.ConnectionString, value);
                    seenInItsTable |= tables.Intersect(field.InClear).Any();
                    found.AddRange(tables.Except(field.InClear).Select(table => $"{field.Property}, sent by {route}, is in the table {table}"));
                    found.AddRange(_log.Lines.Where(line => line.Contains(value, StringComparison.Ordinal)).Select(line => $"{field.Property}, sent by {route}, is logged: {line}"));
                }

                var others = await LeakSweep.AskAsync(stranger, _factory.Services, "Plantmarker", values[0], id);
                found.AddRange(others.Leaks.Select(read => $"{field.Property}, sent by {route}, is shown to somebody else by {read}"));
            }

            Assert.True(seenInItsTable, $"The sweep is blind: {field.Property} was found in none of the tables that keep it.");
        }

        Assert.Contains(_log.Lines, line => line.Contains("/api/v1/customers", StringComparison.Ordinal));
        Assert.True(found.Count == 0, string.Join('\n', found.Distinct(StringComparer.Ordinal)));
    }

    private HttpClient As(string subject)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwtIdentity.CreateToken(subject: subject));
        return client;
    }
}
