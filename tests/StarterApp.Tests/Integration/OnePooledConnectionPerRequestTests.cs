using System.Diagnostics;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc.Testing;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class OnePooledConnectionPerRequestTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions EnumsByName = new(JsonSerializerOptions.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private static readonly TimeSpan FewSeconds = TimeSpan.FromSeconds(10);

    private readonly ApiTestFixture _fixture;
    private readonly ITestOutputHelper _output;
    private readonly List<WebApplicationFactory<IApiMarker>> _factories = [];

    public OnePooledConnectionPerRequestTests(ApiTestFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public async ValueTask DisposeAsync()
    {
        foreach (var factory in _factories)
            await factory.DisposeAsync();
    }

    [Fact]
    public async Task NCallersSendingTheSameRequestAtOnce_AllGetTheirNormalAnswer_OnAPoolOfN_ForEveryRoute_OverSeveralRounds()
    {
        const int poolSize = 4;
        const int rounds = 3;
        var client = HostWithPool(poolSize);
        var callers = Enumerable.Range(1, poolSize).Select(index => new Caller(client, $"pool-caller-{index}", $"pool-tenant-{index}")).ToList();

        for (var round = 1; round <= rounds; round++)
        {
            foreach (var route in Routes)
                await BurstAsync(route, callers, round);
        }
    }

    [Fact]
    public async Task OneRequest_IsAnswered_OnAPoolOfOne_ForEveryRoute()
    {
        var client = HostWithPool(1);
        var callers = new List<Caller> { new(client, "pool-of-one-caller", "pool-of-one-tenant") };

        foreach (var route in Routes)
            await BurstAsync(route, callers, 1);
    }

    [Fact]
    public void EveryApiRouteASignedInCallerReaches_IsInTheList()
    {
        var served = _fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/v1", StringComparison.Ordinal) == true)
            .Where(endpoint => endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is null)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(method => $"{method} {Regex.Replace(endpoint.RoutePattern.RawText!, @":[^}]+\}", "}").TrimEnd('/')}"))
            .ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(served);

        var missing = served.Except(Routes.Select(route => route.Name), StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, "These routes are not in Routes, so nothing checks they hold one pooled connection at a time:\n  " + string.Join("\n  ", missing));
    }

    private HttpClient HostWithPool(int poolSize)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(_fixture.ApplicationConnectionString) { MaxPoolSize = poolSize, Timeout = 3 }.ConnectionString;
        var factory = _fixture.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:database", connectionString));
        _factories.Add(factory);

        var dataSource = factory.Services.GetRequiredService<NpgsqlDataSource>();
        Assert.Equal(poolSize, new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).MaxPoolSize);

        return factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task BurstAsync(Route route, IReadOnlyList<Caller> callers, int round)
    {
        var requests = new List<HttpRequestMessage>();
        foreach (var caller in callers)
            requests.Add(await route.Prepare(caller));

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = Stopwatch.StartNew();
        var sends = callers.Select((caller, index) => Task.Run(async () =>
        {
            await start.Task;
            using var request = requests[index];
            using var response = await caller.Client.SendAsync(request);
            return (response.StatusCode, Body: await response.Content.ReadAsStringAsync());
        })).ToList();
        start.SetResult();

        var all = Task.WhenAll(sends);
        var finished = await Task.WhenAny(all, Task.Delay(FewSeconds));
        Assert.True(finished == all, $"Round {round}, {route.Name}: {callers.Count} callers were not all answered within {FewSeconds.TotalSeconds}s.");
        var answers = await all;
        clock.Stop();
        _output.WriteLine($"Round {round}, {route.Name}: {clock.ElapsedMilliseconds} ms");

        foreach (var (status, body) in answers)
            Assert.True(status == route.Expected, $"Round {round}, {route.Name}: expected {(int)route.Expected}, got {(int)status}: {body}");
    }

    private sealed record Route(string Method, string Template, HttpStatusCode Expected, Func<Caller, Task<HttpRequestMessage>> Prepare)
    {
        public string Name => $"{Method} {Template}";
    }

    private static readonly Route[] Routes =
    [
        new("GET", "/api/v1/products", HttpStatusCode.OK, caller => Ready(caller.Request(HttpMethod.Get, "/api/v1/products"))),
        new("GET", "/api/v1/products/{id}", HttpStatusCode.OK, async caller => caller.Request(HttpMethod.Get, $"/api/v1/products/{await caller.CreateProductAsync()}")),
        new("POST", "/api/v1/products", HttpStatusCode.Created, caller => Ready(caller.Request(HttpMethod.Post, "/api/v1/products", AProduct()))),
        new("PUT", "/api/v1/products/{id}", HttpStatusCode.NoContent, async caller =>
        {
            var id = await caller.CreateProductAsync();
            return caller.Request(HttpMethod.Put, $"/api/v1/products/{id}", new UpdateProductCommand { Id = id, Name = "Renamed", Description = "Changed", Price = 2.5m, Currency = "USD", Stock = 7 });
        }),
        new("DELETE", "/api/v1/products/{id}", HttpStatusCode.NoContent, async caller => caller.Request(HttpMethod.Delete, $"/api/v1/products/{await caller.CreateProductAsync()}")),

        new("GET", "/api/v1/customers", HttpStatusCode.OK, caller => Ready(caller.Request(HttpMethod.Get, "/api/v1/customers"))),
        new("GET", "/api/v1/customers/{id}", HttpStatusCode.OK, async caller => caller.Request(HttpMethod.Get, $"/api/v1/customers/{await caller.CreateCustomerAsync()}")),
        new("POST", "/api/v1/customers", HttpStatusCode.Created, caller => Ready(caller.Request(HttpMethod.Post, "/api/v1/customers", ACustomer()))),
        new("PUT", "/api/v1/customers/{id}", HttpStatusCode.NoContent, async caller =>
        {
            var id = await caller.CreateCustomerAsync();
            return caller.Request(HttpMethod.Put, $"/api/v1/customers/{id}", new UpdateCustomerCommand { Id = id, Name = "Renamed", Email = $"renamed-{Guid.NewGuid():N}@example.com" });
        }),
        new("DELETE", "/api/v1/customers/{id}", HttpStatusCode.NoContent, async caller => caller.Request(HttpMethod.Delete, $"/api/v1/customers/{await caller.CreateCustomerAsync()}")),

        new("GET", "/api/v1/orders/{id}", HttpStatusCode.OK, async caller => caller.Request(HttpMethod.Get, $"/api/v1/orders/{(await caller.CreateOrderAsync()).Order}")),
        new("GET", "/api/v1/orders/customer/{customerId}", HttpStatusCode.OK, async caller => caller.Request(HttpMethod.Get, $"/api/v1/orders/customer/{(await caller.CreateOrderAsync()).Customer}")),
        new("GET", "/api/v1/orders/status/{status}", HttpStatusCode.OK, caller => Ready(caller.Request(HttpMethod.Get, "/api/v1/orders/status/Pending"))),
        new("POST", "/api/v1/orders", HttpStatusCode.Created, async caller =>
        {
            var customer = await caller.CreateCustomerAsync();
            var product = await caller.CreateProductAsync();
            return caller.Request(HttpMethod.Post, "/api/v1/orders", new CreateOrderCommand { CustomerId = customer, Items = [new CreateOrderItemCommand { ProductId = product, Quantity = 1 }] });
        }),
        new("PUT", "/api/v1/orders/{id}/status", HttpStatusCode.OK, async caller =>
        {
            var order = (await caller.CreateOrderAsync()).Order;
            return caller.Request(HttpMethod.Put, $"/api/v1/orders/{order}/status", new UpdateOrderStatusCommand { OrderId = order, Status = OrderStatus.Confirmed });
        }),
        new("POST", "/api/v1/orders/{id}/cancel", HttpStatusCode.OK, async caller => caller.Request(HttpMethod.Post, $"/api/v1/orders/{(await caller.CreateOrderAsync()).Order}/cancel")),

        new("GET", "/api/v1/settings/appearance", HttpStatusCode.OK, caller => Ready(caller.Request(HttpMethod.Get, "/api/v1/settings/appearance"))),
        new("PUT", "/api/v1/settings/appearance", HttpStatusCode.OK, caller => Ready(caller.Request(HttpMethod.Put, "/api/v1/settings/appearance", new UpdateTenantSettingsCommand { Palette = "sky" }))),

        new("GET", "/api/v1/assistant", HttpStatusCode.OK, caller => Ready(caller.Request(HttpMethod.Get, "/api/v1/assistant"))),
        new("GET", "/api/v1/assistant/routes", HttpStatusCode.OK, caller => Ready(caller.Request(HttpMethod.Get, "/api/v1/assistant/routes"))),
        new("POST", "/api/v1/assistant/turns", HttpStatusCode.ServiceUnavailable, caller => Ready(caller.Request(HttpMethod.Post, "/api/v1/assistant/turns",
            new StarterApp.Application.Queries.NextAssistantTurnQuery { Messages = [new() { Role = "user", Text = "List my orders" }] }))),

        new("GET", "/api/auth/session", HttpStatusCode.OK, caller => Ready(caller.Request(HttpMethod.Get, "/api/auth/session"))),
    ];

    private static Task<HttpRequestMessage> Ready(HttpRequestMessage request) => Task.FromResult(request);

    private static CreateProductCommand AProduct() =>
        new() { Name = "Pool Product", Description = "Pool test", Price = 3.5m, Currency = "USD", Stock = 100 };

    private static CreateCustomerCommand ACustomer() =>
        new() { Name = "Pool Customer", Email = $"pool-{Guid.NewGuid():N}@example.com" };

    private sealed class Caller(HttpClient client, string subject, string tenant)
    {
        public HttpClient Client { get; } = client;

        public HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestJwtIdentity.CreateToken(subject, tenant));
            if (body is not null)
                request.Content = JsonContent.Create(body, body.GetType(), options: EnumsByName);
            return request;
        }

        public async Task<int> CreateProductAsync() =>
            (await SendAsync<ProductDto>(Request(HttpMethod.Post, "/api/v1/products", AProduct()))).Id;

        public async Task<int> CreateCustomerAsync() =>
            (await SendAsync<CustomerDto>(Request(HttpMethod.Post, "/api/v1/customers", ACustomer()))).Id;

        public async Task<(Guid Order, int Customer)> CreateOrderAsync()
        {
            var customer = await CreateCustomerAsync();
            var product = await CreateProductAsync();
            var order = await SendAsync<OrderDto>(Request(HttpMethod.Post, "/api/v1/orders",
                new CreateOrderCommand { CustomerId = customer, Items = [new CreateOrderItemCommand { ProductId = product, Quantity = 1 }] }));
            return (order.Id, customer);
        }

        private async Task<T> SendAsync<T>(HttpRequestMessage request)
        {
            using (request)
            {
                using var response = await Client.SendAsync(request);
                Assert.True(response.IsSuccessStatusCode, $"Setting up {request.Method} {request.RequestUri}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
                return (await response.Content.ReadFromJsonAsync<T>(EnumsByName))!;
            }
        }
    }
}
