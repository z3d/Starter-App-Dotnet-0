using Microsoft.Azure.Functions.Worker;

namespace StarterApp.Tests.Infrastructure.Functions;

public class WorkerHealthTests
{
    private static readonly Assembly Functions = typeof(WorkerHealth).Assembly;

    [Fact]
    public void EverySubscriptionTheWorkerReads_IsChecked()
    {
        var triggers = Functions.GetTypes()
            .SelectMany(type => type.GetMethods())
            .SelectMany(method => method.GetParameters())
            .Count(parameter => parameter.GetCustomAttribute<ServiceBusTriggerAttribute>() is not null);

        var subscriptions = WorkerHealth.Subscriptions(Functions);

        Assert.NotEmpty(subscriptions);
        Assert.Equal(triggers, subscriptions.Count);
        Assert.Contains(("domain-events", "email-notifications"), subscriptions);
    }

    [Fact]
    public async Task WithNoServiceBusAndNoDatabase_EveryCheckIsNamedAndUnhealthy()
    {
        var checks = await WorkerHealth.For(serviceBus: null, database: null).CheckAsync(CancellationToken.None);

        Assert.Equal(WorkerHealth.Subscriptions(Functions).Count + 1, checks.Count);
        Assert.Contains("database", checks.Keys);
        Assert.Contains("servicebus-domain-events-email-notifications", checks.Keys);
        Assert.All(checks.Values, status => Assert.Equal("unhealthy (InvalidOperationException)", status));
        Assert.False(WorkerHealth.IsHealthy(checks));
        Assert.False(WorkerHealth.IsReady(checks));
    }

    [Fact]
    public async Task ACheckThatDegrades_IsNamedDegraded_AndTheWorkerStillAnswersReady()
    {
        var health = new WorkerHealth(
        [
            ("servicebus-domain-events-email-notifications", _ => throw new TimeoutException("namespace starterapp.servicebus.windows.net")),
            ("database", _ => Task.CompletedTask),
        ], TimeSpan.FromSeconds(5), new HashSet<string> { "servicebus-domain-events-email-notifications" });

        var checks = await health.CheckAsync(CancellationToken.None);

        Assert.Equal("degraded (TimeoutException)", checks["servicebus-domain-events-email-notifications"]);
        Assert.Equal(WorkerHealth.Healthy, checks["database"]);
        Assert.False(WorkerHealth.IsHealthy(checks));
        Assert.True(WorkerHealth.IsReady(checks));
    }

    [Fact]
    public async Task ADatabaseThatDoesNotAnswer_IsUnhealthy_WhateverServiceBusSays()
    {
        var serviceBus = StarterApp.ServiceDefaults.AzureClientAuthentication.CreateServiceBusClient("starterapp.servicebus.windows.net");
        await serviceBus.DisposeAsync();

        var checks = await WorkerHealth.For(serviceBus, database: null).CheckAsync(CancellationToken.None);

        Assert.Equal("unhealthy (InvalidOperationException)", checks["database"]);
        Assert.StartsWith("degraded (", checks["servicebus-domain-events-email-notifications"], StringComparison.Ordinal);
        Assert.False(WorkerHealth.IsReady(checks));
    }

    [Fact]
    public async Task ADegradedCheckThatHangs_TimesOutDegraded()
    {
        var health = new WorkerHealth([("hangs", token => Task.Delay(Timeout.InfiniteTimeSpan, token))], TimeSpan.FromMilliseconds(50), new HashSet<string> { "hangs" });

        var checks = await health.CheckAsync(CancellationToken.None);

        Assert.Equal("degraded (timed out)", checks["hangs"]);
        Assert.True(WorkerHealth.IsReady(checks));
    }

    [Fact]
    public async Task AFailedCheck_GivesItsTypeAndNeverItsMessage()
    {
        var health = new WorkerHealth(
        [
            ("reads", _ => Task.CompletedTask),
            ("refused", _ => throw new UnauthorizedAccessException("principal 1234 on host db.internal")),
        ], TimeSpan.FromSeconds(5));

        var checks = await health.CheckAsync(CancellationToken.None);

        Assert.Equal(WorkerHealth.Healthy, checks["reads"]);
        Assert.Equal("unhealthy (UnauthorizedAccessException)", checks["refused"]);
        Assert.False(WorkerHealth.IsHealthy(checks));
        Assert.False(WorkerHealth.IsReady(checks));
    }

    [Fact]
    public async Task ACheckThatHangs_TimesOutAndTheOthersStillAnswer()
    {
        var health = new WorkerHealth(
        [
            ("hangs", token => Task.Delay(Timeout.InfiniteTimeSpan, token)),
            ("ignores-the-token", _ => new TaskCompletionSource().Task),
            ("reads", _ => Task.CompletedTask),
        ], TimeSpan.FromMilliseconds(50));

        var checks = await health.CheckAsync(CancellationToken.None);

        Assert.Equal("unhealthy (timed out)", checks["hangs"]);
        Assert.Equal("unhealthy (timed out)", checks["ignores-the-token"]);
        Assert.Equal(WorkerHealth.Healthy, checks["reads"]);
    }

    [Fact]
    public async Task WhenEveryCheckPasses_TheWorkerIsHealthy()
    {
        var health = new WorkerHealth([("reads", _ => Task.CompletedTask)], TimeSpan.FromSeconds(5));

        Assert.True(WorkerHealth.IsHealthy(await health.CheckAsync(CancellationToken.None)));
    }

    // The worker does no work for an HTTP caller: a change is made through the API's routes or the worker's own triggers.
    [Fact]
    public void TheWorkersOnlyHttpAddresses_AreItsProbes()
    {
        var http = Functions.GetTypes()
            .SelectMany(type => type.GetMethods())
            .SelectMany(method => method.GetParameters().Select(parameter => (Method: method, Trigger: parameter.GetCustomAttribute<HttpTriggerAttribute>())))
            .Where(pair => pair.Trigger is not null)
            .OrderBy(pair => pair.Trigger!.Route, StringComparer.Ordinal)
            .ToList();

        Assert.Equal([(typeof(LivenessFunction), LivenessFunction.Route), (typeof(HealthFunction), HealthFunction.Route)],
            http.Select(pair => (pair.Method.DeclaringType, pair.Trigger!.Route)).ToList());
        Assert.All(http, pair =>
        {
            Assert.Equal(["get"], pair.Trigger!.Methods ?? []);
            Assert.Equal(AuthorizationLevel.Anonymous, pair.Trigger.AuthLevel);
        });
    }

    // A constructor's parameter that cannot be built fails every call to the class, and this is the probe that restarts the worker.
    [Fact]
    public void TheLivenessCheck_TakesNothingThatCouldFail()
    {
        var run = typeof(LivenessFunction).GetMethod(nameof(LivenessFunction.RunAsync))!;

        Assert.True(run.IsStatic);
        Assert.Empty(typeof(LivenessFunction).GetConstructors().SelectMany(constructor => constructor.GetParameters()));
        Assert.DoesNotContain(typeof(LivenessFunction).GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic), field => !field.IsLiteral);
        Assert.All(run.GetParameters(), parameter =>
            Assert.True(parameter.ParameterType == typeof(CancellationToken) || parameter.GetCustomAttribute<HttpTriggerAttribute>() is not null, parameter.Name));
    }

    [Fact]
    public void TheLocalStackAndItsTests_WaitOnTheHealthCheck()
    {
        var appHost = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "dev", "StarterApp.AppHost", "Program.cs"));
        var fixture = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "tests", "StarterApp.AppHost.Tests", "AspireE2EFixture.cs"));

        Assert.Contains($".WithHttpHealthCheck(\"/api/{HealthFunction.Route}\")", appHost);
        Assert.Contains($"\"/api/{HealthFunction.Route}\", \"functions\"", fixture);
        Assert.Contains($"\"/api/{LivenessFunction.Route}\", \"functions\"", fixture);
    }
}
