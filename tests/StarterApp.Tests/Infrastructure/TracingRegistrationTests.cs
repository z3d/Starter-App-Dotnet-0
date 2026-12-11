using System.Diagnostics;
using OpenTelemetry.Trace;

namespace StarterApp.Tests.Infrastructure;

public class TracingRegistrationTests
{
    [Theory]
    [InlineData("Npgsql")]
    [InlineData("Azure.Messaging.ServiceBus.ServiceBusSender")]
    [InlineData("Azure.Messaging.ServiceBus.ServiceBusProcessor")]
    public void ServiceDefaults_TraceTheDatabaseAndTheServiceBus(string sourceName)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.AddServiceDefaults();

        using var provider = builder.Services.BuildServiceProvider();
        _ = provider.GetRequiredService<TracerProvider>();

        using var source = new ActivitySource(sourceName);
        using var activity = source.StartActivity("probe");

        Assert.NotNull(activity);
        Assert.True(AppContext.TryGetSwitch("Azure.Experimental.EnableActivitySource", out var enabled) && enabled);
    }
}
