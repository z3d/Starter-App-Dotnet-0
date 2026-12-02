using Anthropic.Exceptions;
using Polly.Timeout;
using StarterApp.Application.Infrastructure.Assistant;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Infrastructure.Outbound;

// Every client is a POST the standard handler retries like a GET (docs/tracker/open/2026-12-02-outbound-posts-retried-and-model-turns-cut-at-ten-seconds.md).
public class OutboundClientResilienceTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    public static TheoryData<string> Clients() => [.. OutboundHost.Clients.Keys];

    public static TheoryData<string, int> RetriedStatuses() => Cross([408, 429, 500, 502, 503, 504]);

    public static TheoryData<string, int> FinalStatuses() => Cross([400, 401, 403, 404, 409, 422]);

    [Theory]
    [MemberData(nameof(RetriedStatuses))]
    public async Task ATransientStatus_IsTriedFourTimes_AndTheLastAnswerReturned(string client, int status)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Answer = _ => new HttpResponseMessage((HttpStatusCode)status);

        var call = host.Post(client);
        await DriveRetries(host, endpoint, Standard.Attempts, Standard.Attempts);

        Assert.Equal((HttpStatusCode)status, (await Waits.Finished(call, "the call to give up")).StatusCode);
        Assert.Equal(Standard.Attempts, endpoint.Count);
        Assert.All(endpoint.Attempts, attempt => Assert.Equal(HttpMethod.Post, attempt.Method));
    }

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task AConnectionFailure_IsTriedFourTimes(string client)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Unreachable = true;

        var call = host.Post(client);
        await DriveRetries(host, endpoint, Standard.Attempts, Standard.Attempts);

        await Assert.ThrowsAsync<HttpRequestException>(() => Waits.Finished(call, "the call to give up"));
        Assert.Equal(Standard.Attempts, endpoint.Count);
    }

    [Theory]
    [MemberData(nameof(FinalStatuses))]
    public async Task AnyOtherStatus_IsTriedOnce(string client, int status)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Answer = _ => new HttpResponseMessage((HttpStatusCode)status);

        var response = await Waits.Finished(host.Post(client), "the call to answer");

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal(1, endpoint.Count);
        Assert.Equal(TimeSpan.Zero, host.Clock.Elapsed);
    }

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task EachAttempt_IsCutAtTenSeconds_AndTheCallAtThirty(string client)
    {
        await using var host = new OutboundHost();
        host.Endpoint(client).Stall = true;

        await StallsUntilTheTotalTimeout(host, host.Endpoint(client), host.Post(client));
    }

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task A429_IsRetriedAfterItsRetryAfter(string client)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Answer = attempt => attempt == 1
            ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(20)) } }
            : new HttpResponseMessage(HttpStatusCode.OK);

        var call = host.Post(client);
        var first = await endpoint.AttemptAsync(1);
        Assert.Equal(TimeSpan.FromSeconds(20), await host.Clock.NextArmedAsync(first.ArmedBefore, Standard.AttemptTimeout, Standard.TotalTimeout));

        host.Clock.Advance(TimeSpan.FromSeconds(20) - Tick);
        Assert.Equal(1, endpoint.Count);
        host.Clock.Advance(Tick);

        Assert.Equal(HttpStatusCode.OK, (await Waits.Finished(call, "the retry to answer")).StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(20), endpoint.Attempts[1].At);
    }

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task TheCallersOwnCancellation_IsNotRetried(string client)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Stall = true;
        using var caller = new CancellationTokenSource();

        var call = host.Post(client, caller.Token);
        await endpoint.AttemptAsync(1);
        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Waits.Finished(call, "the cancelled call to end"));
        Assert.Equal(1, endpoint.Count);
    }

    [Fact]
    public async Task ATokenRefresh_IsPostedFourTimes_WhenTheProviderIsUnavailable()
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(IdentityProviderClient.HttpClientName);
        endpoint.Answer = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        var call = host.Send(IdentityProviderClient.HttpClientName);
        await DriveRetries(host, endpoint, Standard.Attempts, Standard.Attempts);

        var refused = await Assert.ThrowsAsync<IdentityProviderRefusedException>(() => Waits.Finished(call, "the refresh to give up"));
        Assert.False(refused.Refused);
        Assert.Equal(Standard.Attempts, endpoint.Count);
        Assert.All(endpoint.Attempts, attempt => Assert.Equal(HttpMethod.Post, attempt.Method));
    }

    // The model SDK retries twice more itself, each time through the whole pipeline, with real waits of about a second.
    [Fact]
    public async Task AModelTurn_IsPostedTwelveTimes_WhenTheModelIsUnavailable()
    {
        const int sdkTries = 3;
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(ClaudeAssistantModel.HttpClientName);
        endpoint.Answer = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        var call = host.Send(ClaudeAssistantModel.HttpClientName);
        await DriveRetries(host, endpoint, sdkTries * Standard.Attempts, Standard.Attempts);

        await Assert.ThrowsAsync<AnthropicServiceUnavailableException>(() => Waits.Finished(call, "the model turn to give up"));
        Assert.Equal(sdkTries * Standard.Attempts, endpoint.Count);
        Assert.All(endpoint.Attempts, attempt => Assert.Equal(HttpMethod.Post, attempt.Method));
    }

    [Fact]
    public async Task AModelTurn_IsCutAtTenSeconds_AndFailsAtThirty()
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(ClaudeAssistantModel.HttpClientName);
        endpoint.Stall = true;

        await StallsUntilTheTotalTimeout(host, endpoint, host.Send(ClaudeAssistantModel.HttpClientName));
    }

    private static async Task StallsUntilTheTotalTimeout(OutboundHost host, ScriptedEndpoint endpoint, Task call)
    {
        var first = await endpoint.AttemptAsync(1);
        host.Clock.Advance(Standard.AttemptTimeout - Tick);
        Assert.False(first.Token.IsCancellationRequested);
        host.Clock.Advance(Tick);
        Assert.True(first.Token.IsCancellationRequested);

        host.Clock.Advance(await host.Clock.NextArmedAsync(first.ArmedBefore, Standard.AttemptTimeout, Standard.TotalTimeout));
        var second = await endpoint.AttemptAsync(2);
        host.Clock.Advance(Standard.AttemptTimeout);
        Assert.True(second.Token.IsCancellationRequested);

        host.Clock.Advance(await host.Clock.NextArmedAsync(second.ArmedBefore, Standard.AttemptTimeout, Standard.TotalTimeout));
        var third = await endpoint.AttemptAsync(3);
        host.Clock.Advance(Standard.TotalTimeout - host.Clock.Elapsed - Tick);
        Assert.False(third.Token.IsCancellationRequested);
        host.Clock.Advance(Tick);

        await Assert.ThrowsAsync<TimeoutRejectedException>(() => Waits.Finished(call, "the call to time out"));
        Assert.Equal(3, endpoint.Count);
        Assert.Equal(Standard.TotalTimeout, host.Clock.Elapsed);
    }

    private static async Task DriveRetries(OutboundHost host, ScriptedEndpoint endpoint, int attempts, int perPipelineRun)
    {
        for (var number = 1; number <= attempts; number++)
        {
            var attempt = await endpoint.AttemptAsync(number);
            if (number < attempts && number % perPipelineRun != 0)
                host.Clock.Advance(await host.Clock.NextArmedAsync(attempt.ArmedBefore, Standard.AttemptTimeout, Standard.TotalTimeout));
        }
    }

    private static TheoryData<string, int> Cross(int[] statuses)
    {
        var data = new TheoryData<string, int>();
        foreach (var client in OutboundHost.Clients.Keys)
        {
            foreach (var status in statuses)
                data.Add(client, status);
        }
        return data;
    }
}
