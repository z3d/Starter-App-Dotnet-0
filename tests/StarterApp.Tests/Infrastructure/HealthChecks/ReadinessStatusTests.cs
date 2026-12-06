using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure.HealthChecks;
using StarterApp.ServiceDefaults;

namespace StarterApp.Tests.Infrastructure.HealthChecks;

public sealed class ReadinessStatusTests
{
    private static readonly Dictionary<string, string?> EveryDependency = new()
    {
        ["ConnectionStrings:redis"] = "localhost:6379",
        ["ConnectionStrings:servicebus"] = "starterapp.servicebus.windows.net",
        ["PayloadCapture:ConnectionString"] = "UseDevelopmentStorage=true",
    };

    [Theory]
    [InlineData("database", HealthStatus.Unhealthy)]
    [InlineData("database-schema", HealthStatus.Unhealthy)]
    [InlineData("browser-session-cleanup", HealthStatus.Degraded)]
    [InlineData("distributed-cache", HealthStatus.Degraded)]
    [InlineData("servicebus", HealthStatus.Degraded)]
    [InlineData("payload-archive", HealthStatus.Degraded)]
    public void OnlyTheDatabaseAndItsSchema_FailReadiness(string check, HealthStatus whenItFails)
    {
        var services = new ServiceCollection();
        services.AddApiHealthChecks(new ConfigurationBuilder().AddInMemoryCollection(EveryDependency).Build());

        using var provider = services.BuildServiceProvider();
        var registrations = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        Assert.Equal(6, registrations.Count);
        Assert.Equal(whenItFails, registrations.Single(registration => registration.Name == check).FailureStatus);
    }

    [Theory]
    [InlineData("servicebus")]
    [InlineData("payload-archive")]
    [InlineData("distributed-cache")]
    [InlineData("browser-session-cleanup")]
    public async Task ADependencyTheApiServesWithout_AnswersOk_AndTheBodyNamesItDegraded(string failing)
    {
        await using var app = await StartAsync(failing);

        using var response = await app.GetTestClient().GetAsync("/health/readiness");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (status, checks) = await ReadAsync(response);
        Assert.Equal("Degraded", status);
        Assert.Equal("Degraded", checks[failing]);
        Assert.All(checks.Where(check => check.Key != failing), check => Assert.Equal("Healthy", check.Value));
    }

    [Theory]
    [InlineData("database")]
    [InlineData("database-schema")]
    public async Task TheDatabaseOrItsSchemaFailing_AnswersServiceUnavailable(string failing)
    {
        await using var app = await StartAsync(failing);

        using var response = await app.GetTestClient().GetAsync("/health/readiness");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var (status, checks) = await ReadAsync(response);
        Assert.Equal("Unhealthy", status);
        Assert.Equal("Unhealthy", checks[failing]);
    }

    [Theory]
    [InlineData(null, "dev")]
    [InlineData("3f9c2ab", "3f9c2ab")]
    public async Task Readiness_NamesTheBuildItWasGiven_OrDev(string? build, string expected)
    {
        await using var app = await StartAsync(failing: null, build);

        using var response = await app.GetTestClient().GetAsync("/health/readiness");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, Assert.Single(response.Headers.GetValues(ProbeEndpoints.BuildHeader)));
    }

    [Fact]
    public async Task AServiceBusThatCannotBeReached_ReportsWhatItsRegistrationSays()
    {
        var client = AzureClientAuthentication.CreateServiceBusClient("starterapp.servicebus.windows.net");
        await client.DisposeAsync();
        var check = new ServiceBusHealthCheck(client, Options.Create(new OutboxProcessorOptions()));

        Assert.Equal(HealthStatus.Degraded, (await check.CheckHealthAsync(Registered(check, HealthStatus.Degraded))).Status);
        Assert.Equal(HealthStatus.Unhealthy, (await check.CheckHealthAsync(Registered(check, HealthStatus.Unhealthy))).Status);
    }

    [Fact]
    public async Task ACacheThatCannotBeReached_ReportsWhatItsRegistrationSays()
    {
        var check = new DistributedCacheHealthCheck(new UnreachableCache());

        Assert.Equal(HealthStatus.Degraded, (await check.CheckHealthAsync(Registered(check, HealthStatus.Degraded))).Status);
        Assert.Equal(HealthStatus.Unhealthy, (await check.CheckHealthAsync(Registered(check, HealthStatus.Unhealthy))).Status);
    }

    [Fact]
    public async Task AnArchiveThatCannotBeReached_ReportsWhatItsRegistrationSays()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(EveryDependency);
        builder.Services.AddLogging();
        builder.AddPayloadCapture();
        builder.Services.AddApiHealthChecks(builder.Configuration);
        using var host = builder.Build();
        var check = host.Services.GetRequiredService<PayloadArchiveHealthCheck>();
        // A cancelled call fails before anything is sent, so the test needs no storage and no missing one.
        var cancelled = new CancellationToken(canceled: true);

        Assert.Equal(HealthStatus.Degraded, (await check.CheckHealthAsync(Registered(check, HealthStatus.Degraded), cancelled)).Status);
        Assert.Equal(HealthStatus.Unhealthy, (await check.CheckHealthAsync(Registered(check, HealthStatus.Unhealthy), cancelled)).Status);
    }

    private static HealthCheckContext Registered(IHealthCheck check, HealthStatus failureStatus) =>
        new() { Registration = new HealthCheckRegistration("check", check, failureStatus, tags: null) };

    // The API's own registrations, each answered by a check that fails the way a check does when its dependency is down.
    private static async Task<WebApplication> StartAsync(string? failing, string? build = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        // Without the machine's environment variables: a BUILD set there would be the one readiness names.
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(EveryDependency);
        if (build is not null)
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["BUILD"] = build });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddApiHealthChecks(builder.Configuration);
        builder.Services.Configure<HealthCheckServiceOptions>(options =>
        {
            foreach (var registration in options.Registrations)
            {
                var fails = registration.Name == failing;
                registration.Factory = _ => new StubCheck(fails);
            }
        });

        var app = builder.Build();
        app.MapProbeEndpoints();
        await app.StartAsync();
        return app;
    }

    private static async Task<(string? Status, Dictionary<string, string?> Checks)> ReadAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var checks = body.RootElement.GetProperty("checks").EnumerateArray()
            .ToDictionary(check => check.GetProperty("name").GetString()!, check => check.GetProperty("status").GetString());
        return (body.RootElement.GetProperty("status").GetString(), checks);
    }

    private sealed class StubCheck(bool fails) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(fails ? new HealthCheckResult(context.Registration.FailureStatus, "down") : HealthCheckResult.Healthy());
    }

    private sealed class UnreachableCache : IDistributedCache
    {
        public byte[]? Get(string key) => throw new TimeoutException();

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw new TimeoutException();

        public void Refresh(string key) => throw new TimeoutException();

        public Task RefreshAsync(string key, CancellationToken token = default) => throw new TimeoutException();

        public void Remove(string key) => throw new TimeoutException();

        public Task RemoveAsync(string key, CancellationToken token = default) => throw new TimeoutException();

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new TimeoutException();

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => throw new TimeoutException();
    }
}
