namespace StarterApp.Tests.Infrastructure.Outbound;

public sealed class OutboundHostTests
{
    // On Linux each reloading file source holds an inotify instance until the process ends, and a user has 128 for the whole run.
    [Fact]
    public async Task TheHost_WatchesNoConfigurationFile()
    {
        await using var host = new OutboundHost();

        Assert.DoesNotContain(host.Configuration.Sources.OfType<FileConfigurationSource>(), source => source.ReloadOnChange);
    }
}
