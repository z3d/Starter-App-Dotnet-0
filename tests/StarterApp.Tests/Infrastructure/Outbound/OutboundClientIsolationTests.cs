using Polly.CircuitBreaker;
using Polly.RateLimiting;

namespace StarterApp.Tests.Infrastructure.Outbound;

// Asserts today's shared pipeline (docs/tracker/open/2026-12-02-outbound-clients-share-one-resilience-pipeline.md); once fixed, the other client answers.
public class OutboundClientIsolationTests
{
    private const int ConcurrencyLimit = Standard.ConcurrencyLimit;
    private const int BreakerMinimumThroughput = Standard.BreakerMinimumThroughput;

    public static TheoryData<string, string> BothWaysRound()
    {
        var pairs = new TheoryData<string, string>();
        foreach (var stalled in OutboundHost.Clients.Keys)
        {
            foreach (var other in OutboundHost.Clients.Keys.Where(name => name != stalled))
                pairs.Add(stalled, other);
        }
        return pairs;
    }

    [Theory]
    [MemberData(nameof(BothWaysRound))]
    public async Task AStalledClient_FillsTheConcurrencyLimit_TheOtherClientShares(string stalled, string other)
    {
        await using var host = new OutboundHost();
        host.Endpoint(stalled).Stall = true;

        var waiting = Enumerable.Range(0, ConcurrencyLimit).Select(_ => host.Send(stalled)).ToList();
        await host.Endpoint(stalled).AttemptAsync(ConcurrencyLimit);

        await Assert.ThrowsAsync<RateLimiterRejectedException>(() => host.Send(stalled));
        await Assert.ThrowsAsync<RateLimiterRejectedException>(() => host.Send(other));
        Assert.Equal(0, host.Endpoint(other).Count);
        Assert.Equal(TimeSpan.Zero, host.Clock.Elapsed);
        Assert.All(waiting, call => Assert.False(call.IsCompleted));
    }

    [Theory]
    [MemberData(nameof(BothWaysRound))]
    public async Task ABreakerOpenedByOneClient_RefusesTheOtherClient(string failing, string other)
    {
        await using var host = new OutboundHost();
        host.Endpoint(failing).Answer = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var retrying = Enumerable.Range(0, BreakerMinimumThroughput).Select(_ => host.Send(failing)).ToList();
        await host.Endpoint(failing).AttemptAsync(BreakerMinimumThroughput);
        await Waits.Until(() => host.Clock.ArmedOtherThan(Standard.AttemptTimeout, Standard.TotalTimeout) >= BreakerMinimumThroughput,
            "every failed call to have its outcome counted and its retry delay set");

        await Assert.ThrowsAsync<BrokenCircuitException>(() => host.Send(failing));
        await Assert.ThrowsAsync<BrokenCircuitException>(() => host.Send(other));
        Assert.Equal(BreakerMinimumThroughput, host.Endpoint(failing).Count);
        Assert.Equal(0, host.Endpoint(other).Count);
        Assert.Equal(TimeSpan.Zero, host.Clock.Elapsed);
        Assert.All(retrying, call => Assert.False(call.IsCompleted));
    }
}
