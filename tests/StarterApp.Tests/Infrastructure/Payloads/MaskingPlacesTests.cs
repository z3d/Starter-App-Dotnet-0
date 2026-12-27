using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

// It takes the places of the whole process, so no other test runs beside it.
[Collection(PayloadPatternCostTests.AloneOnTheMachine)]
public class MaskingPlacesTests
{
    private const string Small = """{"password":"S3CRET-VALUE","note":"kept"}""";
    private static readonly string Large = $$"""{"password":"S3CRET-VALUE","note":"{{new string('n', MaskingPlaces.Large)}}"}""";

    private readonly InMemoryPayloadArchiveStore _store = new();

    [Theory]
    [InlineData(PayloadCaptureFailureMode.FailOpen)]
    [InlineData(PayloadCaptureFailureMode.FailClosed)]
    public async Task WithEveryPlaceTaken_ALargeRequestIsRefusedBeforeItStarts_AndASmallOneGoesOnAndIsKept(PayloadCaptureFailureMode mode)
    {
        await TakeAllAsync();
        try
        {
            var (large, largeWasDone) = await SendAsync(Large, mode);
            Assert.Equal((StatusCodes.Status503ServiceUnavailable, false, "5"), (large.Response.StatusCode, largeWasDone, large.Response.Headers.RetryAfter.ToString()));
            Assert.Contains(Lines, line => line.Contains("nothing was done", StringComparison.Ordinal) && line.Contains("503", StringComparison.Ordinal));

            var (small, smallWasDone) = await SendAsync(Small, mode);
            Assert.Equal((StatusCodes.Status200OK, true), (small.Response.StatusCode, smallWasDone));
            Assert.Contains(Lines, line => line.Contains("kept", StringComparison.Ordinal));
        }
        finally
        {
            GiveAllBack();
        }

        Assert.True((await SendAsync(Large, mode)).WasDone);
        Assert.DoesNotContain(Lines, line => line.Contains("S3CRET-VALUE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhatIsDoneAlready_WaitsItsTurn_AndIsKeptWhenItHasNone()
    {
        await TakeAllAsync();
        PayloadCaptureRecord? record;
        try
        {
            record = await Sink(PayloadCaptureFailureMode.FailOpen).CaptureAsync(Asked(Large, mayBeRefused: false), CancellationToken.None);
        }
        finally
        {
            GiveAllBack();
        }

        Assert.Equal(Large.Replace("S3CRET-VALUE", "***SECRET***", StringComparison.Ordinal), record!.Payload);
        Assert.True(int.Parse(record.Metadata["waitedToBeMaskedMs"], System.Globalization.CultureInfo.InvariantCulture) >= 900);
    }

    [Fact]
    public async Task WhenAsManyWaitAsMay_TheNextIsRefusedAtOnce_AndThoseThatWaitedAreDone()
    {
        await TakeAllAsync();
        var waiting = Enumerable.Range(0, MaskingPlaces.MayWait).Select(_ => Sink(PayloadCaptureFailureMode.FailOpen, waitSeconds: 60).CaptureAsync(Asked(Large, mayBeRefused: true), CancellationToken.None)).ToList();
        Assert.Equal(MaskingPlaces.MayWait, MaskingPlaces.Waiting);

        await Assert.ThrowsAsync<PayloadArchiveBusyException>(() => Sink(PayloadCaptureFailureMode.FailOpen, waitSeconds: 60).CaptureAsync(Asked(Large, mayBeRefused: true), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20)));

        GiveAllBack();
        Assert.All(await Task.WhenAll(waiting), record => Assert.Contains("***SECRET***", record!.Payload, StringComparison.Ordinal));
        Assert.Equal(0, MaskingPlaces.Waiting);
        // A place that was not given back would be gone until the process ends.
        await TakeAllAsync();
        GiveAllBack();
    }

    private IEnumerable<string> Lines => _store.Lines.Values.SelectMany(lines => lines);

    private async Task<(HttpContext Context, bool WasDone)> SendAsync(string body, PayloadCaptureFailureMode mode)
    {
        var wasDone = false;
        var options = Options(mode, 1);
        var middleware = new PayloadCaptureMiddleware(_ =>
        {
            wasDone = true;
            return Task.CompletedTask;
        }, Sink(mode), TimeProvider.System, options, NullLogger<PayloadCaptureMiddleware>.Instance);
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Request.Method = "POST";
        context.Request.Path = "/api/v1/orders";
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
        context.Response.Body = new MemoryStream();
        await middleware.InvokeAsync(context);
        return (context, wasDone);
    }

    private static PayloadCaptureRequest Asked(string body, bool mayBeRefused) =>
        new() { Channel = PayloadCaptureChannels.Http, Operation = "POST /api/v1/orders", ContentType = "application/json", Payload = body, MayBeRefused = mayBeRefused };

    private static IOptions<PayloadCaptureOptions> Options(PayloadCaptureFailureMode mode, int waitSeconds) =>
        Microsoft.Extensions.Options.Options.Create(new PayloadCaptureOptions { HttpFailureMode = mode, MaskingWaitSeconds = waitSeconds });

    private PayloadCaptureSink Sink(PayloadCaptureFailureMode mode, int waitSeconds = 1)
    {
        var options = Options(mode, waitSeconds);
        return new PayloadCaptureSink(_store, new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);
    }

    private static async Task TakeAllAsync()
    {
        for (var place = 0; place < MaskingPlaces.AtOnce; place++)
            Assert.True(await MaskingPlaces.TakeAsync(mayBeRefused: true, TimeSpan.FromSeconds(1), CancellationToken.None));
    }

    private static void GiveAllBack()
    {
        for (var place = 0; place < MaskingPlaces.AtOnce; place++)
            MaskingPlaces.GiveBack();
    }
}
