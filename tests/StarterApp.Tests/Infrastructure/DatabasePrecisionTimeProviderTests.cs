using StarterApp.ServiceDefaults;

namespace StarterApp.Tests.Infrastructure;

public sealed class DatabasePrecisionTimeProviderTests
{
    private static readonly DateTimeOffset Nine = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ToStoredPrecision_DropsTheTicksFinerThanAMicrosecond()
    {
        Assert.Equal(Nine.AddTicks(1_234_560), DatabasePrecisionTimeProvider.ToStoredPrecision(Nine.AddTicks(1_234_567)));
        Assert.Equal(Nine.AddTicks(1_234_560), DatabasePrecisionTimeProvider.ToStoredPrecision(Nine.AddTicks(1_234_560)));
    }

    [Fact]
    public void GetUtcNow_IsAWholeMicrosecond()
    {
        Assert.Equal(0, DatabasePrecisionTimeProvider.Instance.GetUtcNow().Ticks % TimeSpan.TicksPerMicrosecond);
    }

    [Fact]
    public void TheApplicationsClock_IsTheMicrosecondOne()
    {
        var services = new ServiceCollection();
        services.AddCallerIdentity();

        Assert.Same(DatabasePrecisionTimeProvider.Instance, services.BuildServiceProvider().GetRequiredService<TimeProvider>());
    }

    [Fact]
    public void AHostWithTheServiceDefaults_UsesTheMicrosecondClock()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.AddServiceDefaults();
        builder.AddPayloadCapture();
        builder.Services.AddCallerIdentity();

        Assert.Same(DatabasePrecisionTimeProvider.Instance, builder.Services.BuildServiceProvider().GetRequiredService<TimeProvider>());
    }
}
