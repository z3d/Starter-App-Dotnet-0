namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class HealthEndpointTests : IAsyncLifetime
{
    private readonly ApiTestFixture _fixture;

    public HealthEndpointTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async ValueTask InitializeAsync()
    {
        await _fixture.ResetDatabaseAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("/health/liveness")]
    [InlineData("/health/readiness")]
    public async Task HealthEndpoints_ShouldReturnSuccess(string path)
    {
        var response = await _fixture.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Liveness_AnswersFromTheProcessAloneWithoutEvaluatingDependencies()
    {
        var response = await _fixture.Client.GetAsync("/health/liveness");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("alive", body.RootElement.GetProperty("status").GetString());
        Assert.True(body.RootElement.TryGetProperty("timestampUtc", out _));
    }

    [Fact]
    public async Task Readiness_RunsTheReadyAndDurableChecks()
    {
        var response = await _fixture.Client.GetAsync("/health/readiness");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ApiTestFixture.Build, Assert.Single(response.Headers.GetValues(StarterApp.Application.Infrastructure.ProbeEndpoints.BuildHeader)));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", body.RootElement.GetProperty("status").GetString());

        var checks = body.RootElement.GetProperty("checks").EnumerateArray()
            .ToDictionary(check => check.GetProperty("name").GetString()!, check => check.GetProperty("status").GetString());

        // Redis, Service Bus and the payload archive join only when configured; this fixture runs without them.
        Assert.Equal("Healthy", checks["database"]);
        Assert.Equal("Healthy", checks["database-schema"]);
    }
}
