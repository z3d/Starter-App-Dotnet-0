using Polly.CircuitBreaker;
using Polly.RateLimiting;

namespace StarterApp.Tests.Infrastructure.Outbound;

public class OutboundClientIsolationTests
{
    private const int ConcurrencyLimit = Standard.ConcurrencyLimit;
    private const int BreakerMinimumThroughput = Standard.BreakerMinimumThroughput;

    public static TheoryData<string, string, bool> BothWaysRound()
    {
        var cases = new TheoryData<string, string, bool>();
        foreach (var sameHost in new[] { false, true })
        {
            foreach (var stalled in OutboundHost.Clients.Keys)
            {
                foreach (var other in OutboundHost.Clients.Keys.Where(name => name != stalled))
                    cases.Add(stalled, other, sameHost);
            }
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(BothWaysRound))]
    public async Task AStalledClient_FillsOnlyItsOwnConcurrencyLimit(string stalled, string other, bool sameHost)
    {
        await using var host = new OutboundHost(sameHost);
        host.Endpoint(stalled).Stall = true;

        var waiting = Enumerable.Range(0, ConcurrencyLimit).Select(_ => host.Send(stalled)).ToList();
        await host.Endpoint(stalled).AttemptAsync(ConcurrencyLimit);

        await Refused<RateLimiterRejectedException>(host.Send(stalled));
        await Waits.Finished(host.Send(other), "the other client to answer");

        Assert.Equal(1, host.Endpoint(other).Count);
        Assert.Equal(TimeSpan.Zero, host.Clock.Elapsed);
        Assert.All(waiting, call => Assert.False(call.IsCompleted));
        SameHostWhenAsked(host, stalled, other, sameHost);
    }

    [Theory]
    [MemberData(nameof(BothWaysRound))]
    public async Task ABreakerOpenedByOneClient_DoesNotRefuseTheOther(string failing, string other, bool sameHost)
    {
        await using var host = new OutboundHost(sameHost);
        host.Endpoint(failing).Answer = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var calls = Enumerable.Range(0, BreakerMinimumThroughput).Select(_ => host.Send(failing)).ToList();
        await Waits.Until(() => host.Endpoint(failing).Count >= BreakerMinimumThroughput
                && (calls.All(call => call.IsCompleted) || host.Clock.ArmedOtherThan(Standard.AttemptTimeout, Standard.TotalTimeout) >= BreakerMinimumThroughput),
            "every failed call to have its outcome counted");

        await Refused<BrokenCircuitException>(host.Send(failing));
        await Waits.Finished(host.Send(other), "the other client to answer");

        Assert.Equal(1, host.Endpoint(other).Count);
        Assert.Equal(TimeSpan.Zero, host.Clock.Elapsed);
        SameHostWhenAsked(host, failing, other, sameHost);
    }

    private static async Task Refused<TRejection>(Task call)
        where TRejection : Exception
    {
        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => Waits.Finished(call, "the refused call to end"));
        for (var exception = thrown; exception is not null; exception = exception.InnerException)
        {
            if (exception is TRejection)
                return;
        }
        Assert.Fail($"Expected the call to be refused with {typeof(TRejection).Name}, but it threw {thrown}");
    }

    private static void SameHostWhenAsked(OutboundHost host, string first, string second, bool sameHost)
    {
        if (sameHost)
            Assert.Equal(host.Endpoint(first).Attempts[0].Uri!.Authority, host.Endpoint(second).Attempts[0].Uri!.Authority);
        else
            Assert.NotEqual(host.Endpoint(first).Attempts[0].Uri!.Authority, host.Endpoint(second).Attempts[0].Uri!.Authority);
    }
}
