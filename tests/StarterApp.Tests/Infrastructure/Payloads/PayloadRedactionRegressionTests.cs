using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Tests.Infrastructure.Payloads;

public class PayloadRedactionRegressionTests
{
    [Theory]
    [InlineData("application/json")]
    [InlineData(null)]
    public async Task CaptureAsync_WithMalformedJson_SuppressesSensitiveLogValues(string? contentType)
    {
        const string payload = "{\"password\":\"sentinel-password\",";
        var store = new InMemoryPayloadArchiveStore();
        var logger = new RecordingLogger();
        var sink = CreateSink(store, logger, new PayloadCaptureOptions());

        var record = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = contentType,
            Payload = payload
        }, CancellationToken.None);

        Assert.NotNull(record);
        Assert.Equal("{\"password\":\"***SECRET***\",", record.Payload);
        Assert.NotEmpty(logger.Messages);
        Assert.DoesNotContain(logger.Messages, message => message.Contains("sentinel-password", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("text/plain; charset=utf-8")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task CaptureAsync_WithFreeText_LogsOnlySizeAndHashButArchivesTheBodyWithoutItsSecrets(string contentType)
    {
        const string payload = "password=sentinel-password&tfn=123456789&contact=ada@example.com";
        const string archived = "password=***SECRET***&tfn=***TAXNUM***&contact=ada@example.com";
        var store = new InMemoryPayloadArchiveStore();
        var logger = new RecordingLogger();
        var sink = CreateSink(store, logger, new PayloadCaptureOptions());

        var record = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = contentType,
            Payload = payload
        }, CancellationToken.None);

        Assert.NotNull(record);
        Assert.Equal(archived, record.Payload);
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(archived)));
        Assert.Contains(logger.Messages, message => message.Contains($"payload suppressed, {archived.Length} bytes, sha256={hash}", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, message => message.Contains("sentinel-password", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, message => message.Contains("123456789", StringComparison.Ordinal));
    }

    [Fact]
    public void Redact_TextPlainThatIsJson_IsScreenedAsJsonRatherThanSuppressed()
    {
        var redactor = new JsonPayloadRedactor(Options.Create(new PayloadCaptureOptions { LogKeptFieldNames = ["total"] }));

        var redacted = redactor.Redact("""{"total":42,"password":"sentinel-password"}""", "text/plain");

        Assert.Contains("\"total\":42", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel-password", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_WithDuplicateJsonKeys_SuppressesThePayloadInsteadOfThrowing()
    {
        // JsonNode reports duplicate property names as ArgumentException rather than JsonException.
        // The redactor is a public IPayloadRedactor, so its suppression contract must hold for
        // every parse failure, not only for callers wrapped in the sink's broad catch.
        var redactor = new JsonPayloadRedactor(Options.Create(new PayloadCaptureOptions()));

        var redacted = redactor.Redact("{\"customerId\":1,\"customerId\":2,\"password\":\"sentinel-password\"}", "application/json");

        Assert.Equal("[invalid JSON payload suppressed]", redacted);
    }

    [Theory]
    [InlineData("""{"tags":["a",":"],"password":"8642-MARKER","note":"cut he""")]
    [InlineData("""{"tags":["a"," :"],"more":["b"],"accessToken":"8642-MARKER","note":"cut he""")]
    [InlineData("""{"a":["x",":"],"b":{"c":["y",":"],"password":"8642-MARKER"},"note":"cut he""")]
    [InlineData("""{"password":"1111-MARKER","password":"2222-MARKER"}""")]
    [InlineData("""{"child":{"password":"1111-MARKER"},"child":{"password":"2222-MARKER"}}""")]
    [InlineData("""[{"password":"1111-MARKER","PASSWORD":"2222-MARKER","password":"3333-MARKER"}]""")]
    public void Redact_WhenTheCaptureIsCutShortOrNamesAPropertyTwice_LetsNoSecretThrough(string payload)
    {
        var redactor = new JsonPayloadRedactor(Options.Create(new PayloadCaptureOptions()));

        Assert.DoesNotContain("MARKER", redactor.Redact(payload, "application/json"), StringComparison.Ordinal);
        Assert.DoesNotContain("MARKER", redactor.Redact(payload, "text/plain"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvokeAsync_WhenJsonCaptureIsTruncated_SuppressesSensitiveLogValues()
    {
        const string prefix = "{\"password\":\"sentinel-password\",";
        var options = new PayloadCaptureOptions { MaxPayloadBytes = Encoding.UTF8.GetByteCount(prefix) };
        var store = new InMemoryPayloadArchiveStore();
        var logger = new RecordingLogger();
        var sink = CreateSink(store, logger, options);
        var middleware = new PayloadCaptureMiddleware(_ => Task.CompletedTask, sink, TimeProvider.System,
            Options.Create(options), NullLogger<PayloadCaptureMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/api/v1/customers";
        context.Request.ContentType = "application/json";
        context.Request.Headers[CorrelationContext.HeaderName] = "truncated-json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(prefix + "\"padding\":\"more text\"}"));
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        var archive = store.Lines.Single(pair => pair.Key.EndsWith("/truncated-json.jsonl", StringComparison.Ordinal));
        using var row = JsonDocument.Parse(archive.Value[0]);
        Assert.True(row.RootElement.GetProperty("payloadTruncated").GetBoolean());
        Assert.Equal("{\"password\":\"***SECRET***\"", row.RootElement.GetProperty("payload").GetString());
        Assert.Contains(PayloadSecretMasker.RestLeftOut, row.RootElement.GetProperty("payloadSkipReason").GetString(), StringComparison.Ordinal);
        Assert.NotEmpty(logger.Messages);
        Assert.DoesNotContain(logger.Messages, message => message.Contains("sentinel-password", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\"password\":{\"customerId\":\"sentinel-private-id\"},\"customerId\":42}", "password")]
    [InlineData("{\"privateDetails\":[{\"nested\":{\"customerId\":\"sentinel-private-id\"}}],\"customerId\":42}", "private")]
    public async Task CaptureAsync_WithSensitiveAncestor_ExcludesTheWholeSubtreeFromIndexesAndLogs(string payload, string sensitiveName)
    {
        var store = new InMemoryPayloadArchiveStore();
        var logger = new RecordingLogger();
        var sink = CreateSink(store, logger, new PayloadCaptureOptions { SensitivePropertyNames = [sensitiveName] });

        var record = await sink.CaptureAsync(new PayloadCaptureRequest
        {
            Channel = "http",
            Operation = "POST /api/v1/customers",
            ContentType = "application/json",
            Payload = payload
        }, CancellationToken.None);

        Assert.NotNull(record);
        Assert.DoesNotContain("sentinel-private-id", PayloadSecretMasker.IsSecretName(sensitiveName) ? record.Payload : string.Empty, StringComparison.Ordinal);
        var reference = Assert.Single(record.EntityReferences);
        Assert.Equal("42", reference.EntityId);
        Assert.DoesNotContain(store.Lines.Keys, key => key.Contains("sentinel-private-id", StringComparison.Ordinal));
        Assert.NotEmpty(logger.Messages);
        Assert.DoesNotContain(logger.Messages, message => message.Contains("sentinel-private-id", StringComparison.Ordinal));
        Assert.Contains(store.Lines.Keys, key => key.StartsWith("entity-index/customer/42/", StringComparison.Ordinal));
    }

    private static PayloadCaptureSink CreateSink(InMemoryPayloadArchiveStore store, RecordingLogger logger, PayloadCaptureOptions options)
        => new(store, new JsonPayloadRedactor(Options.Create(options)), TimeProvider.System, Options.Create(options), logger);

    private sealed class RecordingLogger : ILogger<PayloadCaptureSink>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }
}
