using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;

namespace StarterApp.AppHost.Tests;

public class ResourceReportTests
{
    [Fact]
    public async Task APartThatEndedWithAnError_SaysWhatItLoggedLast_AndTheOthersDoNot()
    {
        var builder = DistributedApplication.CreateBuilder(new DistributedApplicationOptions { DisableDashboard = true });
        var failed = builder.AddResource(new Part("failed")).Resource;
        var ended = builder.AddResource(new Part("ended")).Resource;
        var running = builder.AddResource(new Part("running")).Resource;
        await using var app = builder.Build();
        var notifications = app.Services.GetRequiredService<ResourceNotificationService>();
        foreach (var (part, state, exitCode) in new (Part, string, int?)[] { (failed, KnownResourceStates.Exited, 1), (ended, KnownResourceStates.Exited, 0), (running, KnownResourceStates.Running, null) })
            await notifications.PublishUpdateAsync(part, snapshot => snapshot with { State = state, ExitCode = exitCode });

        var report = AspireE2EFixture.Describe(app, part => Enumerable.Range(1, 50).Select(line => $"{part.Name} line {line}."));

        Assert.Contains("failed: Exited, exit code 1", report, StringComparison.Ordinal);
        Assert.Contains("failed line 50.", report, StringComparison.Ordinal);
        Assert.DoesNotContain("failed line 10.", report, StringComparison.Ordinal);
        Assert.DoesNotContain("ended line", report, StringComparison.Ordinal);
        Assert.DoesNotContain("running line", report, StringComparison.Ordinal);
    }

    private sealed class Part(string name) : Resource(name);
}
