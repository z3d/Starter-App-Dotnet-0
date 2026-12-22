using Anthropic.Exceptions;
using StarterApp.Application.Infrastructure.Assistant;
using StarterApp.Application.Infrastructure.Identity.Session;
using StarterApp.Application.Infrastructure.Upstream;

namespace StarterApp.Tests.Infrastructure.Outbound;

public class OutboundClientResilienceTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);
    private static readonly TimeSpan TurnBudget = TimeSpan.FromSeconds(new AssistantOptions().TurnTimeoutSeconds);

    public static TheoryData<string> Clients() => [.. OutboundHost.Clients.Keys];

    public static TheoryData<string, int> FailedStatuses() => Cross([400, 401, 403, 404, 408, 409, 422, 429, 500, 502, 503, 504]);

    // Each client's attempt timeout: the identity provider keeps the standard one, the model's is the turn's budget.
    private static TimeSpan AttemptTimeout(string client) =>
        client == ClaudeAssistantModel.HttpClientName ? TurnBudget : Standard.AttemptTimeout;

    [Theory]
    [MemberData(nameof(FailedStatuses))]
    public async Task AFailedPost_IsSentOnce_AndItsAnswerReturned(string client, int status)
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
    public async Task AFailedGet_IsStillTriedFourTimes(string client)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Answer = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        var call = host.Get(client);
        await DriveRetries(host, endpoint, Standard.Attempts);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Waits.Finished(call, "the call to give up")).StatusCode);
        Assert.Equal(Standard.Attempts, endpoint.Count);
    }

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task APostThatCannotConnect_IsSentOnce_AndFailsAsAnUnreachableUpstream(string client)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Unreachable = true;

        var failure = await Assert.ThrowsAsync<UpstreamServiceException>(() => Waits.Finished(host.Post(client), "the call to fail"));

        AssertUnreachable(client, failure);
        Assert.Equal(1, endpoint.Count);
    }

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task AGetThatCannotConnect_IsTriedAsOftenAsTheStandardRetryAllows_ThenFailsAsAnUnreachableUpstream(string client)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Unreachable = true;

        var call = host.Get(client);
        await DriveRetries(host, endpoint, Standard.Attempts);

        var failure = await Assert.ThrowsAsync<UpstreamServiceException>(() => Waits.Finished(call, "the call to give up"));

        AssertUnreachable(client, failure);
        Assert.Equal(Standard.Attempts, endpoint.Count);
    }

    [Fact]
    public void AnUnreachableUpstreamAnswers502_WhereABareConnectionFailureWouldAnswer500()
    {
        Assert.Equal(StatusCodes.Status500InternalServerError, WebApplicationExtensions.ResolveExceptionStatusCode(new HttpRequestException("Connection refused")));
    }

    private static void AssertUnreachable(string client, UpstreamServiceException failure)
    {
        Assert.False(failure.IsPermanent);
        Assert.Equal(client, failure.Service);
        Assert.IsType<HttpRequestException>(failure.InnerException);
        Assert.Equal(StatusCodes.Status502BadGateway, WebApplicationExtensions.ResolveExceptionStatusCode(failure));
    }

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task APost_IsCutAtItsClientsAttemptTimeout_AsAnUpstreamFailure(string client)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(client);
        endpoint.Stall = true;

        await CutAt(host, endpoint, host.Post(client), AttemptTimeout(client));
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

    [Theory]
    [InlineData("refresh")]
    [InlineData("code")]
    public async Task ATokenCall_IsPostedOnce_WhenTheProviderIsUnavailable(string grant)
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(IdentityProviderClient.HttpClientName);
        endpoint.Answer = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        var refused = await Assert.ThrowsAsync<IdentityProviderRefusedException>(() => Waits.Finished(TokenCall(host, grant), "the token call to fail"));

        Assert.False(refused.Refused);
        Assert.Equal(HttpMethod.Post, endpoint.Attempts.Single().Method);
    }

    [Fact]
    public async Task ATokenCallTheProviderNeverAnswers_IsCutAtTenSeconds_AsAnUpstreamFailure_NotARefusal()
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(IdentityProviderClient.HttpClientName);
        endpoint.Stall = true;

        var failure = await CutAt(host, endpoint, host.Send(IdentityProviderClient.HttpClientName), Standard.AttemptTimeout);

        Assert.True(IdentityProviderClient.Failed(failure, CancellationToken.None));
    }

    [Fact]
    public async Task AModelTurn_IsPostedThreeTimes_WhenTheModelIsUnavailable()
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(ClaudeAssistantModel.HttpClientName);
        endpoint.Answer = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<AnthropicServiceUnavailableException>(() => Waits.Finished(host.Send(ClaudeAssistantModel.HttpClientName), "the turn to give up"));

        Assert.Equal(3, endpoint.Count);
        Assert.Equal(TimeSpan.Zero, host.Clock.Elapsed);
    }

    [Fact]
    public async Task TheModelSdk_KeepsNoTimeLimitOfItsOwn()
    {
        await using var host = new OutboundHost();
        var client = (Anthropic.AnthropicClient)typeof(ClaudeAssistantModel)
            .GetField("_client", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(host.Assistant)!;

        Assert.Equal(Timeout.InfiniteTimeSpan, client.Timeout);
    }

    [Fact]
    public async Task AModelTurn_IsPostedOnce_WhenTheModelSaysNotToRetry()
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(ClaudeAssistantModel.HttpClientName);
        endpoint.Answer = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Headers = { { "x-should-retry", "false" } } };

        await Assert.ThrowsAsync<AnthropicServiceUnavailableException>(() => Waits.Finished(host.Send(ClaudeAssistantModel.HttpClientName), "the turn to give up"));

        Assert.Equal(1, endpoint.Count);
    }

    [Fact]
    public async Task AModelTurnTheModelNeverAnswers_IsCutAtTheTurnsBudget()
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(ClaudeAssistantModel.HttpClientName);
        endpoint.Stall = true;

        await CutAt(host, endpoint, host.Send(ClaudeAssistantModel.HttpClientName), TurnBudget);
    }

    [Fact]
    public async Task ARetryAfterLongerThanTheTurnsBudget_EndsTheTurnAtTheBudget()
    {
        await using var host = new OutboundHost();
        var endpoint = host.Endpoint(ClaudeAssistantModel.HttpClientName);
        endpoint.Answer = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(50)) } };

        var call = host.Send(ClaudeAssistantModel.HttpClientName);
        await endpoint.AttemptAsync(1);
        host.Clock.Advance(TurnBudget - Tick);
        Assert.False(call.IsCompleted);
        host.Clock.Advance(Tick);

        var failure = await Assert.ThrowsAsync<UpstreamServiceException>(() => Waits.Finished(call, "the turn to end at its budget"));
        Assert.False(failure.IsPermanent);
        Assert.Equal(1, endpoint.Count);
    }

    private static Task TokenCall(OutboundHost host, string grant) => grant == "code"
        ? host.IdentityProviderClient.ExchangeCodeAsync(host.DefaultIssuer, "code", "verifier", new Uri("https://web.test/signed-in"), host.Ending)
        : host.Send(IdentityProviderClient.HttpClientName);

    private static async Task<UpstreamServiceException> CutAt(OutboundHost host, ScriptedEndpoint endpoint, Task call, TimeSpan timeout)
    {
        var attempt = await endpoint.AttemptAsync(1);
        host.Clock.Advance(timeout - Tick);
        Assert.False(attempt.Token.IsCancellationRequested);
        host.Clock.Advance(Tick);

        var failure = await Assert.ThrowsAsync<UpstreamServiceException>(() => Waits.Finished(call, "the call to be cut"));
        Assert.False(failure.IsPermanent);
        Assert.Equal(1, endpoint.Count);
        Assert.Equal(timeout, host.Clock.Elapsed);
        return failure;
    }

    private static async Task DriveRetries(OutboundHost host, ScriptedEndpoint endpoint, int attempts)
    {
        for (var number = 1; number <= attempts; number++)
        {
            var attempt = await endpoint.AttemptAsync(number);
            if (number < attempts)
                host.Clock.Advance(await host.Clock.NextArmedAsync(attempt.ArmedBefore, Standard.AttemptTimeout, Standard.TotalTimeout, TurnBudget, 2 * TurnBudget));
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
