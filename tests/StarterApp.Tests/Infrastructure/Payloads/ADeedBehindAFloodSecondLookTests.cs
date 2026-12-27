using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

[Collection(PayloadPatternCostTests.AloneOnTheMachine)]
public class ADeedBehindAFloodSecondLookTests
{
    // Anybody can send large bodies before sign-in. A person who sends them, or knows that somebody does, must not get a small change of their own past the archive: the change goes on, and what it said is nowhere.
    [Fact]
    public async Task ASmallChangeSentBehindLargeBodies_IsInTheArchive()
    {
        var options = Options.Create(new PayloadCaptureOptions());
        var sink = new PayloadCaptureSink(new InMemoryPayloadArchiveStore(), new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);
        var large = $"[{string.Concat(Enumerable.Repeat("{\"pin\":1},", 100_000))}0]";
        const string deed = """{"payee":"62-000 1234","amount":9000}""";

        // As on a server with more cores than places, or one whose pool has grown under the flood.
        ThreadPool.GetMinThreads(out var workers, out var ports);
        ThreadPool.SetMinThreads(40, ports);
        var flood = Enumerable.Range(0, 40).Select(_ => Task.Run(() => CaptureAsync(large))).ToArray();
        await Task.Delay(50);
        var record = await CaptureAsync(deed);
        await Task.WhenAll(flood);
        ThreadPool.SetMinThreads(workers, ports);

        Assert.Equal(deed, record!.Payload);

        Task<PayloadCaptureRecord?> CaptureAsync(string body) =>
            sink.CaptureAsync(new PayloadCaptureRequest { Channel = PayloadCaptureChannels.Http, Operation = "POST /api/v1/payments", ContentType = "application/json", Payload = body }, CancellationToken.None);
    }
}
