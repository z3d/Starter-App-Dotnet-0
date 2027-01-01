using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

// docs/decisions/2026-12-27-load-never-costs-a-record.md. Load that anybody can make loses no record; an archive that is broken follows the channel's setting, and what it loses is counted.
[Collection(PayloadPatternCostTests.AloneOnTheMachine)]
public class LoadNeverCostsARecordSecondLookTests
{
    private const string InAProcessOfItsOwn = "SECOND_LOOK_SMALL_BODIES";

    [Theory]
    [InlineData(PayloadCaptureFailureMode.FailOpen, true, 1)]
    [InlineData(PayloadCaptureFailureMode.FailClosed, false, 0)]
    public async Task WithABrokenArchive_TheSettingDecides_AndWhatIsLostIsCounted(PayloadCaptureFailureMode mode, bool isDone, long isCounted)
    {
        long lost = 0;
        using var listener = new MeterListener { InstrumentPublished = (instrument, meters) => { if (instrument.Name == "starterapp.payload_capture.records_lost") meters.EnableMeasurementEvents(instrument); } };
        listener.SetMeasurementEventCallback<long>((_, count, tags, _) =>
        {
            if (tags.ToArray().Any(tag => tag.Key == "direction" && (string?)tag.Value == "inbound"))
                Interlocked.Add(ref lost, count);
        });
        listener.Start();
        var options = Options.Create(new PayloadCaptureOptions { HttpFailureMode = mode });
        var sink = new PayloadCaptureSink(new Store(_ => throw new IOException("The archive is down.")), new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);
        var wasDone = false;
        var middleware = new PayloadCaptureMiddleware(_ =>
        {
            wasDone = true;
            return Task.CompletedTask;
        }, sink, TimeProvider.System, options, NullLogger<PayloadCaptureMiddleware>.Instance);
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Request.Method = "POST";
        context.Request.Path = "/api/v1/payments";
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream("""{"amount":9000}"""u8.ToArray());
        context.Response.Body = new MemoryStream();

        await Record.ExceptionAsync(() => middleware.InvokeAsync(context));

        Assert.Equal((isDone, isCounted), (wasDone, lost));
    }

    // Each is just under what has to wait, so all are let in whatever is held, and each holds its room until a slow archive has its line.
    [Fact]
    public async Task ManyBodiesJustTooSmallToWait_LoseNoRecord()
    {
        if (Environment.GetEnvironmentVariable(InAProcessOfItsOwn) is not null)
        {
            await FloodAsync();
            return;
        }

        var start = new ProcessStartInfo("dotnet", ["exec", typeof(LoadNeverCostsARecordSecondLookTests).Assembly.Location, "-method", $"{typeof(LoadNeverCostsARecordSecondLookTests).FullName}.{nameof(ManyBodiesJustTooSmallToWait_LoseNoRecord)}"]) { RedirectStandardError = true, RedirectStandardOutput = true };
        start.Environment[InAProcessOfItsOwn] = "1";
        start.Environment["DOTNET_GCHeapHardLimit"] = "0x30000000";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5));

        Assert.True(process.ExitCode == 0, $"It ended with {process.ExitCode}: {string.Concat((await errors + await output).Take(1500))}");
    }

    private static async Task FloodAsync()
    {
        ThreadPool.SetMinThreads(64, 64);
        var options = Options.Create(new PayloadCaptureOptions());
        var budget = new PayloadMemoryBudget(PayloadMemoryBudget.DefaultBytes);
        var sink = new PayloadCaptureSink(new Store(_ => Task.Delay(1000)), new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance, budget: budget);
        var body = $"[{string.Concat(Enumerable.Repeat("\"\",", PayloadMemoryBudget.Large / 3 - 1))}0]";
        Assert.True(body.Length < PayloadMemoryBudget.Large);
        var (lost, refused, failed) = (0, 0, 0);

        for (var round = 0; round < 3; round++)
            await Task.WhenAll(Enumerable.Range(0, 1500).Select(_ => Task.Run(async () =>
            {
                try
                {
                    if (await sink.CaptureAsync(new PayloadCaptureRequest { Channel = PayloadCaptureChannels.Http, Operation = "POST /api/v1/payments", ContentType = "application/json", Payload = new string(body.AsSpan()), MayBeRefused = true }, CancellationToken.None) is null)
                        Interlocked.Increment(ref lost);
                }
                catch (PayloadArchiveBusyException)
                {
                    Interlocked.Increment(ref refused);
                }
                // Before it was masked: the request fails, and nothing is done.
                catch (OutOfMemoryException)
                {
                    Interlocked.Increment(ref failed);
                }
            })));

        Assert.True(lost == 0, $"{lost} of 4500 went on without a record, {refused} were refused and {failed} failed for want of memory.");
    }

    private sealed class Store(Func<string, Task> append) : IPayloadArchiveStore
    {
        public async Task AppendLineAsync(string blobName, string line, CancellationToken cancellationToken)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(line);
            await append(blobName);
            GC.KeepAlive(bytes);
        }

        public Task<PayloadArchiveDeleteResult> DeleteOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
