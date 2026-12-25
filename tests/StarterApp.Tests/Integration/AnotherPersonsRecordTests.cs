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
        var id = await PlantAsync();

        // Its owner finds it, by name and by id, so the sweep can see what it looks for.
        var own = await LeakSweep.AskAsync(_fixture.Client, _fixture.Services, Typed, Hidden, id);
        Assert.True(own.Leaks.Any(route => route.Contains($"?search={Typed}", StringComparison.Ordinal)) && own.Leaks.Any(route => route.EndsWith($"/{id}", StringComparison.Ordinal)),
            $"the owner's own sweep is blind; it asked:\n{string.Join('\n', own.Asked)}");

        using var client = _fixture.CreateUnauthenticatedClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwtIdentity.CreateToken(subject: subject, tenantId: tenant));
        var others = await LeakSweep.AskAsync(client, _fixture.Services, Typed, Hidden, id);

        Assert.Equal(own.Asked, others.Asked);
        Assert.Empty(others.Leaks);
    }

    private async Task<int> PlantAsync()
    {
        using var response = await _fixture.Client.PostAsJsonAsync("/api/v1/customers",
            new CreateCustomerCommand { Name = $"{Typed} {Hidden}", Email = $"{Hidden}@example.test" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CustomerDto>())!.Id;
    }
}
