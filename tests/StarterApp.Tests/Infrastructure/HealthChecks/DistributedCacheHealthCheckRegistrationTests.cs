using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace StarterApp.Tests.Infrastructure.HealthChecks;

public class DistributedCacheHealthCheckRegistrationTests
{
    [Fact]
    public void AnUnreachableQueryCache_DegradesTheApi_RatherThanFailingIt()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:redis"] = "localhost:6379",
        }).Build();

        services.AddApiHealthChecks(configuration);

        using var provider = services.BuildServiceProvider();
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value
            .Registrations.Single(r => r.Name == "distributed-cache");
        Assert.Equal(HealthStatus.Degraded, registration.FailureStatus);
        Assert.Contains("durable", registration.Tags);
    }

    [Fact]
    public void AFailingSessionCleanup_DegradesTheApi_RatherThanFailingIt()
    {
        var services = new ServiceCollection();
        services.AddApiHealthChecks(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value
            .Registrations.Single(r => r.Name == "browser-session-cleanup");
        Assert.Equal(HealthStatus.Degraded, registration.FailureStatus);
        Assert.Contains("durable", registration.Tags);
    }
}
