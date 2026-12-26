using System.Diagnostics;
using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

// It takes the places of the whole process, so no other test runs beside it.
[Collection(PayloadPatternCostTests.AloneOnTheMachine)]
public class MaskingPlacesTests
{
    private static readonly PayloadCaptureRequest Asked = new() { Channel = PayloadCaptureChannels.Http, Operation = "POST /api/v1/orders", ContentType = "application/json", Payload = """{"password":"S3CRET-VALUE","note":"kept"}""" };

    private readonly InMemoryPayloadArchiveStore _store = new();

    [Fact]
    public async Task WithEveryPlaceTaken_TheBodyIsLeftOutWithItsReason_AndNothingWaitsLong()
    {
        await TakeAllAsync();
        try
        {
            var watch = Stopwatch.StartNew();
            var record = await Sink(PayloadCaptureFailureMode.FailOpen).CaptureAsync(Asked, CancellationToken.None);

            Assert.Equal((MaskingPlaces.TooMany, MaskingPlaces.TooMany), (record!.Payload, record.PayloadSkipReason));
            Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
            Assert.Contains(_store.Lines.Values.SelectMany(lines => lines), line => line.Contains("too many at once", StringComparison.Ordinal));
            Assert.DoesNotContain(_store.Lines.Values.SelectMany(lines => lines), line => line.Contains("S3CRET-VALUE", StringComparison.Ordinal));
        }
        finally
        {
            GiveAllBack();
        }

        Assert.Equal("""{"password":"***SECRET***","note":"kept"}""", (await Sink(PayloadCaptureFailureMode.FailOpen).CaptureAsync(Asked, CancellationToken.None))!.Payload);
    }

    [Fact]
    public async Task AChannelThatMustHaveItsRecord_WaitsForAPlace()
    {
        await TakeAllAsync();
        var capture = Sink(PayloadCaptureFailureMode.FailClosed).CaptureAsync(Asked, CancellationToken.None);
        await Task.Delay(MaskingPlaces.AMoment * 3);
        var isWaiting = !capture.IsCompleted;
        GiveAllBack();

        Assert.True(isWaiting);
        Assert.Equal("""{"password":"***SECRET***","note":"kept"}""", (await capture)!.Payload);
    }

    // A place that was not given back would be gone until the process ends.
    [Fact]
    public async Task ManyAtOnce_AreEachMaskedOrLeftOut_AndEveryPlaceIsGivenBack()
    {
        var body = $"[{string.Concat(Enumerable.Repeat("\"TFN 123456782 \",", 20_000))}0]";
        var records = await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => Task.Run(() => Sink(PayloadCaptureFailureMode.FailOpen).CaptureAsync(new PayloadCaptureRequest { Channel = PayloadCaptureChannels.Http, Operation = "POST /api/v1/orders", ContentType = "application/json", Payload = body }, CancellationToken.None))));

        Assert.All(records, record => Assert.DoesNotContain("123456782", record!.Payload, StringComparison.Ordinal));
        Assert.Contains(records, record => record!.PayloadSkipReason is null);
        await TakeAllAsync();
        GiveAllBack();
    }

    private PayloadCaptureSink Sink(PayloadCaptureFailureMode mode)
    {
        var options = Options.Create(new PayloadCaptureOptions { HttpFailureMode = mode });
        return new PayloadCaptureSink(_store, new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);
    }

    private static async Task TakeAllAsync()
    {
        for (var place = 0; place < MaskingPlaces.AtOnce; place++)
            Assert.True(await MaskingPlaces.TakeAsync(untilThereIsOne: false, CancellationToken.None));
    }

    private static void GiveAllBack()
    {
        for (var place = 0; place < MaskingPlaces.AtOnce; place++)
            MaskingPlaces.GiveBack();
    }
}
