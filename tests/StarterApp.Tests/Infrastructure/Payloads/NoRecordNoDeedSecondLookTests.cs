using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

public class NoRecordNoDeedSecondLookTests
{
    // Masking has eight places, and what follows it has none: the line for the archive is several times the body again. With 200 bodies of a megabyte and 768 MiB of memory, 12 to 48 captures in each round ended so, were taken for a store that failed, and the request went on without a record.
    [Fact]
    public async Task ALargeRequestWhoseRecordRunsOutOfMemory_IsNotDone()
    {
        var options = Options.Create(new PayloadCaptureOptions());
        var sink = new PayloadCaptureSink(new StoreWithNoMemoryLeft(), new JsonPayloadRedactor(options), TimeProvider.System, options, NullLogger<PayloadCaptureSink>.Instance);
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
        context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes($$"""{"amount":9000,"note":"{{new string('n', 100_000)}}"}"""));
        context.Response.Body = new MemoryStream();

        await Record.ExceptionAsync(() => middleware.InvokeAsync(context));

        Assert.False(wasDone);
    }

    private sealed class StoreWithNoMemoryLeft : IPayloadArchiveStore
    {
#pragma warning disable CA2201 // It stands for the runtime's own.
        public Task AppendLineAsync(string blobName, string line, CancellationToken cancellationToken) => Task.FromException(new OutOfMemoryException());
#pragma warning restore CA2201

        public Task<PayloadArchiveDeleteResult> DeleteOlderThanAsync(DateTimeOffset cutoffUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
