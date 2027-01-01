using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

// docs/decisions/2026-12-27-load-never-costs-a-record.md. Whatever is sent at once, what is done is in the archive.
[Collection(PayloadPatternCostTests.AloneOnTheMachine)]
public class PayloadMemoryBudgetTests
{
    private const string InAProcessOfItsOwn = "PAYLOAD_MEMORY_FLOOD";
    private const int Megabyte = 1 << 20;
    private const string Small = """{"password":"S3CRET-VALUE","note":"kept"}""";
    private static readonly string Large = $$"""{"password":"S3CRET-VALUE","note":"{{new string('n', PayloadMemoryBudget.Ordinary)}}"}""";

    private readonly InMemoryPayloadArchiveStore _store = new();
    private readonly PayloadMemoryBudget _budget = new(16 * Megabyte);

    private IEnumerable<string> Lines => _store.Lines.Values.SelectMany(lines => lines);

    [Theory]
    [InlineData(PayloadCaptureFailureMode.FailOpen)]
    [InlineData(PayloadCaptureFailureMode.FailClosed)]
    public async Task WithNoRoom_ALargeRequestIsRefusedBeforeItStarts_AndASmallOneGoesOnAndIsKept(PayloadCaptureFailureMode mode)
    {
        using (await FillAsync())
        {
            var (large, largeWasDone) = await SendAsync(Large, mode);
            Assert.Equal((StatusCodes.Status503ServiceUnavailable, false, "5"), (large.Response.StatusCode, largeWasDone, large.Response.Headers.RetryAfter.ToString()));
            Assert.Contains(Lines, line => line.Contains("nothing was done", StringComparison.Ordinal) && line.Contains("503", StringComparison.Ordinal));

            var (small, smallWasDone) = await SendAsync(Small, mode);
            Assert.Equal((StatusCodes.Status200OK, true), (small.Response.StatusCode, smallWasDone));
            Assert.Contains(Lines, line => line.Contains("kept", StringComparison.Ordinal));
        }

        Assert.True((await SendAsync(Large, mode)).WasDone);
        Assert.DoesNotContain(Lines, line => line.Contains("S3CRET-VALUE", StringComparison.Ordinal));
        Assert.Equal(0, _budget.HeldBytes);
    }

    [Fact]
    public async Task WhatIsDoneAlready_WaitsAsLongAsItMust_AndIsKept()
    {
        var full = await FillAsync();
        var capture = Sink(PayloadCaptureFailureMode.FailOpen).CaptureAsync(Asked(Large, mayBeRefused: false), CancellationToken.None);
        await Task.Delay(1500);
        Assert.False(capture.IsCompleted);
        full.Dispose();

        var record = await capture;
        Assert.Equal(Large.Replace("S3CRET-VALUE", "***SECRET***", StringComparison.Ordinal), record!.Payload);
        Assert.True(int.Parse(record.Metadata["waitedForRoomMs"], System.Globalization.CultureInfo.InvariantCulture) >= 1000);
    }

    [Fact]
    public async Task Room_IsGivenInTurn_AndGivenBackByThoseWhoLeave()
    {
        var full = await FillAsync();
        using var left = new CancellationTokenSource();
        var leaves = _budget.TakeAsync(Megabyte, null, left.Token);
        var tires = _budget.TakeAsync(Megabyte, TimeSpan.FromMilliseconds(50), CancellationToken.None);
        var stays = _budget.TakeAsync(Megabyte, null, CancellationToken.None);
        await left.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaves);
        Assert.Null(await tires);
        Assert.False(stays.IsCompleted);

        full.Dispose();
        (await stays)!.Dispose();
        Assert.Equal(0, _budget.HeldBytes);
    }

    [Fact]
    public void WhatIsRead_HasAShareOfItsOwn()
    {
        var arriving = new List<PayloadArrival>();
        PayloadArrival next;
        while ((next = _budget.Read()).Hold(Megabyte / 4) && arriving.Count < 100)
            arriving.Add(next);

        Assert.InRange(arriving.Count, 1, 99);
        arriving.ForEach(body => body.Dispose());
        using var again = _budget.Read();
        Assert.True(again.Hold(Megabyte));
    }

    // Each says that a megabyte is coming, sends a little of it, and no more.
    [Theory]
    [InlineData(5 * 1024, 9)]
    [InlineData(5 * 1024, 30)]
    [InlineData(200 * 1024, 200)]
    public async Task ThoseWhoSendSlowly_KeepNoOrdinaryChangeOut_AndAreEndedInTime(int sent, int senders)
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(DateTimeOffset.UtcNow);
        var slow = Enumerable.Range(0, senders).Select(_ => SendAsync(new Stalls(sent), PayloadCaptureFailureMode.FailOpen, clock)).ToList();

        var (ordinary, wasDone) = await SendAsync(Large[..(20 * 1024)], PayloadCaptureFailureMode.FailOpen);
        Assert.Equal((StatusCodes.Status200OK, true), (ordinary.Response.StatusCode, wasDone));

        clock.Advance(TimeSpan.FromSeconds(61));
        var ended = await Task.WhenAll(slow).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.All(ended, one => Assert.False(one.WasDone));
        Assert.Contains(ended, one => one.Context.Response.StatusCode == StatusCodes.Status408RequestTimeout);
        Assert.All(ended, one => Assert.Contains(one.Context.Response.StatusCode, new[] { StatusCodes.Status408RequestTimeout, StatusCodes.Status503ServiceUnavailable }));
        Assert.Contains(Lines, line => line.Contains("took too long to arrive", StringComparison.Ordinal) && line.Contains("408", StringComparison.Ordinal));
        using var whole = _budget.Read();
        Assert.True(whole.Hold(Megabyte));
    }

    // The bound is worth what it holds to: in a process with 768 MiB, 200 bodies of a megabyte at once, the dearest to write, and an archive that takes its time.
    [Fact]
    public async Task AFloodInLittleMemory_LosesNoRecordOfWhatWasDone()
    {
        if (Environment.GetEnvironmentVariable(InAProcessOfItsOwn) is not null)
        {
            await FloodAsync();
            return;
        }

        var start = new ProcessStartInfo("dotnet", ["exec", typeof(PayloadMemoryBudgetTests).Assembly.Location, "-method", $"{typeof(PayloadMemoryBudgetTests).FullName}.{nameof(AFloodInLittleMemory_LosesNoRecordOfWhatWasDone)}"]) { RedirectStandardError = true, RedirectStandardOutput = true };
        start.Environment[InAProcessOfItsOwn] = "1";
        start.Environment["DOTNET_GCHeapHardLimit"] = "0x30000000";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5));

        Assert.True(process.ExitCode == 0, $"It ended with {process.ExitCode}: {string.Concat((await errors + await output).Take(3000))}");
        Assert.Contains("Total: 1,", await output, StringComparison.Ordinal);
    }

    private static async Task FloodAsync()
    {
        ThreadPool.SetMinThreads(64, 64);
        var store = new SlowStore();
        var options = Options.Create(new PayloadCaptureOptions());
        var budget = new PayloadMemoryBudget(PayloadMemoryBudget.DefaultBytes);
        var sink = new PayloadCaptureSink(store, new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance, budget: budget);
        var done = new ConcurrentBag<string>();
        var refused = 0;
        var middleware = new PayloadCaptureMiddleware(context =>
        {
            done.Add(context.TraceIdentifier);
            return Task.CompletedTask;
        }, sink, TimeProvider.System, options, NullLogger<PayloadCaptureMiddleware>.Instance, budget);
        // Quotes take six letters each in the archive's line.
        var dear = System.Text.Encoding.UTF8.GetBytes($"[{string.Concat(Enumerable.Repeat("\"\",", Megabyte / 3 - 1))}0]");
        var plain = System.Text.Encoding.UTF8.GetBytes(Small);

        for (var round = 0; round < 3; round++)
            await Task.WhenAll(Enumerable.Range(0, 200).Select(n => Task.Run(async () =>
            {
                var context = Context(new MemoryStream(n % 10 == 0 ? plain : dear));
                await middleware.InvokeAsync(context);
                if (context.Response.StatusCode == StatusCodes.Status503ServiceUnavailable)
                    Interlocked.Increment(ref refused);
            })));

        Assert.Equal(600, done.Count + refused);
        Assert.True(done.Count > 60 && refused > 0, $"{done.Count} were done and {refused} refused, so this was no flood, or nothing but one.");
        Assert.Empty(done.Except(store.Kept));
        Assert.Equal(0, budget.HeldBytes);
    }

    private async Task<IDisposable> FillAsync() => (await _budget.TakeAsync(100 * Megabyte, null, CancellationToken.None))!;

    private Task<(HttpContext Context, bool WasDone)> SendAsync(string body, PayloadCaptureFailureMode mode) =>
        SendAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body)), mode, TimeProvider.System);

    private async Task<(HttpContext Context, bool WasDone)> SendAsync(Stream body, PayloadCaptureFailureMode mode, TimeProvider clock)
    {
        var wasDone = false;
        var middleware = new PayloadCaptureMiddleware(_ =>
        {
            wasDone = true;
            return Task.CompletedTask;
        }, Sink(mode), clock, Asking(mode), NullLogger<PayloadCaptureMiddleware>.Instance, _budget);
        var context = Context(body);
        await middleware.InvokeAsync(context);
        return (context, wasDone);
    }

    private static DefaultHttpContext Context(Stream body)
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Request.Method = "POST";
        context.Request.Path = "/api/v1/orders";
        context.Request.ContentType = "application/json";
        context.Request.Body = body;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static PayloadCaptureRequest Asked(string body, bool mayBeRefused) =>
        new() { Channel = PayloadCaptureChannels.Http, Operation = "POST /api/v1/orders", ContentType = "application/json", Payload = body, MayBeRefused = mayBeRefused };

    private static IOptions<PayloadCaptureOptions> Asking(PayloadCaptureFailureMode mode) => Options.Create(new PayloadCaptureOptions { HttpFailureMode = mode, LargeBodyWaitSeconds = 1 });

    private PayloadCaptureSink Sink(PayloadCaptureFailureMode mode) =>
        new(_store, new JsonPayloadRedactor(Asking(mode)), TimeProvider.System, Asking(mode), NullLogger<PayloadCaptureSink>.Instance, budget: _budget);

    // Holds the line as a slow upload would, and keeps whose it was.
    // A body of which some has come, and the rest never does.
    private sealed class Stalls(int sent) : MemoryStream(new byte[sent])
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position < Length)
                return await base.ReadAsync(buffer, cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    private sealed class SlowStore : IPayloadArchiveStore
    {
        private readonly ConcurrentDictionary<string, bool> _kept = new(StringComparer.Ordinal);

        public ICollection<string> Kept => _kept.Keys;

        public async Task AppendLineAsync(string blobName, string line, CancellationToken cancellationToken)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(line);
            await Task.Delay(50, cancellationToken);
            if (bytes.Length > 0 && blobName.StartsWith("archive/", StringComparison.Ordinal) && !line.Contains("nothing was done", StringComparison.Ordinal))
                _kept[Path.GetFileNameWithoutExtension(blobName)] = true;
        }

        public Task<PayloadArchiveDeleteResult> DeleteOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
