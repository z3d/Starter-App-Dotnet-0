using System.Net.Http.Headers;

namespace StarterApp.Tests.Integration;

/// <summary>
/// One person's record is planted, and everybody who must not see it asks every read of the API for it. A derived project plants its own
/// people here and asks as each kind of person it keeps apart: another customer, another customer's staff, another organisation.
/// </summary>
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed class AnotherPersonsRecordTests : IAsyncLifetime
{
    private const string Typed = "Qxvane";
    private const string Hidden = "Leakmarker";

    private readonly ApiTestFixture _fixture;

    public AnotherPersonsRecordTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("another-person", TestJwtIdentity.DefaultTenantId)]
    [InlineData("another-person", "another-tenant")]
    [InlineData(TestJwtIdentity.DefaultSubject, "another-tenant")]
    public async Task ARecord_IsInNoAnswerToAnybodyElse(string subject, string tenant)
    {
        var (id, order) = await PlantAsync();

        // Its owner finds it, by name and by id, so the sweep can see what it looks for.
        var own = await LeakSweep.AskAsync(_fixture.Client, _fixture.Services, Typed, Hidden, id, order);
        Assert.True(own.Leaks.Any(route => route.Contains($"?search={Typed}", StringComparison.Ordinal)) && own.Leaks.Any(route => route.EndsWith($"/{id}", StringComparison.Ordinal)),
            $"the owner's own sweep is blind; it asked:\n{string.Join('\n', own.Asked)}");
        foreach (var opened in new[] { $"/api/v1/customers/{id}", $"/api/v1/orders/{order}", $"/api/v1/orders/customer/{id}" })
            Assert.Contains($"GET {opened}", own.Opened);

        using var client = _fixture.CreateUnauthenticatedClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwtIdentity.CreateToken(subject: subject, tenantId: tenant));
        // Signed in and let in, or finding nothing would prove nothing.
        using (var list = await client.GetAsync("/api/v1/customers"))
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var others = await LeakSweep.AskAsync(client, _fixture.Services, Typed, Hidden, id, order);

        Assert.Equal(own.Asked, others.Asked);
        Assert.Empty(others.Leaks);
        Assert.Empty(others.Opened);
    }

    private async Task<(int Customer, Guid Order)> PlantAsync()
    {
        var customer = (await MadeAsync<CustomerDto>("/api/v1/customers", new CreateCustomerCommand { Name = $"{Typed} {Hidden}", Email = $"{Hidden}@example.test" })).Id;
        var product = (await MadeAsync<ProductDto>("/api/v1/products", new CreateProductCommand { Name = "A lamp", Description = "For a desk", Price = 20m, Currency = "USD", Stock = 5 })).Id;
        return (customer, (await MadeAsync<OrderDto>("/api/v1/orders", new CreateOrderCommand { CustomerId = customer, Items = [new CreateOrderItemCommand { ProductId = product, Quantity = 1 }] })).Id);
    }

    private async Task<T> MadeAsync<T>(string path, object command)
    {
        using var response = await _fixture.Client.PostAsJsonAsync(path, command);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
