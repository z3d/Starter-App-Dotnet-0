using System.Text;
using Microsoft.Extensions.Options;
using Serilog.Context;
using StarterApp.ServiceDefaults.Payloads;

namespace StarterApp.Application.Infrastructure.Payloads;

public sealed class PayloadCaptureMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IPayloadCaptureSink _payloadCaptureSink;
    private readonly TimeProvider _timeProvider;
    private readonly PayloadCaptureOptions _options;
    private readonly ILogger<PayloadCaptureMiddleware> _logger;
    private readonly PayloadMemoryBudget _budget;

    public PayloadCaptureMiddleware(
        RequestDelegate next,
        IPayloadCaptureSink payloadCaptureSink,
        TimeProvider timeProvider,
        IOptions<PayloadCaptureOptions> options,
        ILogger<PayloadCaptureMiddleware> logger,
        PayloadMemoryBudget? budget = null)
    {
        _next = next;
        _payloadCaptureSink = payloadCaptureSink;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
        _budget = budget ?? PayloadMemoryBudget.Shared;
    }

    // Hardcoded on purpose. Only the probes and the web app's pages and files are skipped, and a setting would let a business route opt out of the audit trail.
    internal static readonly IReadOnlySet<string> ProbeSkipRoutes = new HashSet<string>(StringComparer.Ordinal)
    {
        "/health/liveness",
        "/health/readiness"
    };

    public async Task InvokeAsync(HttpContext context)
    {
        if ((context.Request.Path.Value is { } path && ProbeSkipRoutes.Contains(path)) || WebApp.WebAppHosting.IsWebAppRequest(context))
        {
            await _next(context);
            return;
        }

        var correlationId = ResolveCorrelationId(context, out var hadInboundCorrelationId);
        context.TraceIdentifier = correlationId;

        // The caller's request header is left as sent. The cleaned-up id is what gets echoed and stored.
        if (!hadInboundCorrelationId)
            context.Request.Headers[CorrelationContext.HeaderName] = correlationId;

        context.Response.Headers[CorrelationContext.HeaderName] = correlationId;

        // UseExceptionHandler clears the response headers. An OnStarting callback runs after that, so error responses still get the echo.
        context.Response.OnStarting(static state =>
        {
            var (response, id) = ((HttpResponse, string))state;
            response.Headers[CorrelationContext.HeaderName] = id;
            return Task.CompletedTask;
        }, (context.Response, correlationId));

        using var correlationScope = CorrelationContext.Push(correlationId);
        using var logScope = LogContext.PushProperty("CorrelationId", correlationId);

        var startedUtc = _timeProvider.GetUtcNow();
        PayloadCaptureRecord? requestRecord;
        try
        {
            requestRecord = await CaptureRequestAsync(context, correlationId, startedUtc);
        }
        catch (PayloadArchiveBusyException busy)
        {
            await RefuseAsync(context, correlationId, startedUtc, busy);
            return;
        }

        var originalResponseBody = context.Response.Body;
        await using var responseBody = new BoundedCaptureStream(originalResponseBody, _options.MaxPayloadBytes);
        context.Response.Body = responseBody;

        try
        {
            await _next(context);
            await IndexEntitiesIfAuthenticatedAsync(context, requestRecord, await CaptureResponseAsync(context, correlationId, startedUtc, responseBody));
        }
        catch (OperationCanceledException)
        {
            // A client hanging up must not stop the audit record, so the buffered bytes are captured with a token the client cannot cancel.
            _logger.LogWarning("HTTP request was canceled for correlation {CorrelationId}; capturing the partial response for audit", correlationId);
            await IndexEntitiesIfAuthenticatedAsync(context, requestRecord, await CaptureResponseAsync(context, correlationId, startedUtc, responseBody));
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "HTTP request failed before response payload capture completed for correlation {CorrelationId}", correlationId);
            throw;
        }
        finally
        {
            context.Response.Body = originalResponseBody;
        }
    }

    // Capture runs before authentication, so the entity index lines are written here instead. An anonymous caller's ids never reach the index.
    private async Task IndexEntitiesIfAuthenticatedAsync(HttpContext context, params PayloadCaptureRecord?[] records)
    {
        if (context.RequestServices?.GetService<ICurrentUser>() is not { IsAuthenticated: true })
            return;

        foreach (var record in records)
        {
            if (record is { EntityReferences.Count: > 0 })
                await _payloadCaptureSink.IndexEntitiesAsync(record, CancellationToken.None);
        }
    }

    private async Task<PayloadCaptureRecord?> CaptureRequestAsync(HttpContext context, string correlationId, DateTimeOffset startedUtc)
    {
        var metadata = new Dictionary<string, string>
        {
            ["method"] = context.Request.Method,
            ["path"] = context.Request.Path.Value ?? string.Empty,
            ["queryString"] = context.Request.QueryString.Value ?? string.Empty
        };

        if (!ShouldCaptureContentType(context.Request.ContentType))
        {
            return await _payloadCaptureSink.CaptureAsync(new PayloadCaptureRequest
            {
                CorrelationId = correlationId,
                TimestampUtc = startedUtc,
                Direction = "inbound",
                Channel = PayloadCaptureChannels.Http,
                Operation = $"{context.Request.Method} {context.Request.Path}",
                ContentType = context.Request.ContentType,
                DeferEntityIndex = true,
                PayloadSkipReason = BuildUnsupportedContentTypeReason(context.Request.ContentType),
                PayloadSizeBytes = context.Request.ContentLength,
                Metadata = metadata
            }, context.RequestAborted);
        }

        context.Request.EnableBuffering();

        using var room = _budget.Read();
        var payload = await ReadInTimeAsync(context, room);
        context.Request.Body.Position = 0;

        return await _payloadCaptureSink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = correlationId,
            TimestampUtc = startedUtc,
            Direction = "inbound",
            Channel = PayloadCaptureChannels.Http,
            Operation = $"{context.Request.Method} {context.Request.Path}",
            ContentType = context.Request.ContentType,
            DeferEntityIndex = true,
            Payload = payload.Value,
            PayloadTruncated = payload.Truncated,
            PayloadSizeBytes = payload.PayloadSizeBytes,
            CapturedPayloadBytes = payload.CapturedPayloadBytes,
            PayloadSkipReason = payload.Truncated ? $"Payload exceeded configured limit of {_options.MaxPayloadBytes} bytes" : null,
            Metadata = metadata,
            MayBeRefused = true
        }, context.RequestAborted);
    }

    // Nothing was done, and the archive says that it was asked.
    private async Task RefuseAsync(HttpContext context, string correlationId, DateTimeOffset startedUtc, PayloadArchiveBusyException busy)
    {
        var status = busy.TookTooLong ? StatusCodes.Status408RequestTimeout : StatusCodes.Status503ServiceUnavailable;
        await _payloadCaptureSink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = correlationId,
            TimestampUtc = startedUtc,
            Direction = "inbound",
            Channel = PayloadCaptureChannels.Http,
            Operation = $"{context.Request.Method} {context.Request.Path}",
            ContentType = context.Request.ContentType,
            StatusCode = status,
            PayloadSkipReason = busy.Message,
            PayloadSizeBytes = context.Request.ContentLength,
            DeferEntityIndex = true,
            Metadata = new Dictionary<string, string> { ["method"] = context.Request.Method, ["path"] = context.Request.Path.Value ?? string.Empty }
        }, context.RequestAborted);
        context.Response.Headers.RetryAfter = "5";
        await Results.Problem(busy.Message, statusCode: status).ExecuteAsync(context);
    }

    private async Task<PayloadCaptureRecord?> CaptureResponseAsync(HttpContext context, string correlationId, DateTimeOffset startedUtc, BoundedCaptureStream responseBody)
    {
        var metadata = new Dictionary<string, string>
        {
            ["method"] = context.Request.Method,
            ["path"] = context.Request.Path.Value ?? string.Empty,
            ["statusCode"] = context.Response.StatusCode.ToString(CultureInfo.InvariantCulture),
            ["action"] = AuditAction.Resolve(context)
        };

        // Audit blobs may hold personal information, by policy. Logs stay redacted.
        if (context.RequestServices?.GetService<ICurrentUser>() is { IsAuthenticated: true } currentUser)
        {
            metadata["subject"] = currentUser.Subject;
            metadata["tenantId"] = currentUser.TenantId;
        }

        // CancellationToken.None on purpose. A client hanging up must not stop the audit record once the response exists.
        if (!ShouldCaptureContentType(context.Response.ContentType))
        {
            return await _payloadCaptureSink.CaptureAsync(new PayloadCaptureRequest
            {
                CorrelationId = correlationId,
                TimestampUtc = startedUtc,
                Direction = "outbound",
                Channel = PayloadCaptureChannels.Http,
                Operation = $"{context.Request.Method} {context.Request.Path}",
                ContentType = context.Response.ContentType,
                StatusCode = context.Response.StatusCode,
                DeferEntityIndex = true,
                PayloadSkipReason = BuildUnsupportedContentTypeReason(context.Response.ContentType),
                PayloadSizeBytes = responseBody.TotalBytesWritten,
                Metadata = metadata
            }, CancellationToken.None);
        }

        return await _payloadCaptureSink.CaptureAsync(new PayloadCaptureRequest
        {
            CorrelationId = correlationId,
            TimestampUtc = startedUtc,
            Direction = "outbound",
            Channel = PayloadCaptureChannels.Http,
            Operation = $"{context.Request.Method} {context.Request.Path}",
            ContentType = context.Response.ContentType,
            StatusCode = context.Response.StatusCode,
            DeferEntityIndex = true,
            Payload = responseBody.GetCapturedPayload(),
            PayloadTruncated = responseBody.Truncated,
            PayloadSizeBytes = responseBody.TotalBytesWritten,
            CapturedPayloadBytes = responseBody.CapturedBytes,
            PayloadSkipReason = responseBody.Truncated ? $"Payload exceeded configured limit of {_options.MaxPayloadBytes} bytes" : null,
            Metadata = metadata
        }, CancellationToken.None);
    }

    private static string ResolveCorrelationId(HttpContext context, out bool hadInboundCorrelationId)
    {
        if (context.Request.Headers.TryGetValue(CorrelationContext.HeaderName, out var values) && !string.IsNullOrWhiteSpace(values.FirstOrDefault()))
        {
            hadInboundCorrelationId = true;
            return CorrelationContext.Sanitize(values.First()!);
        }

        hadInboundCorrelationId = false;
        return CorrelationContext.Create();
    }

    private bool ShouldCaptureContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
            return true;

        if (_options.CapturedContentTypes.Length == 0)
            return true;

        var mediaType = contentType.Split(';', 2, StringSplitOptions.TrimEntries)[0];
        return _options.CapturedContentTypes.Any(pattern => MatchesContentTypePattern(mediaType, pattern));
    }

    private static bool MatchesContentTypePattern(string mediaType, string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern) || pattern == "*/*")
            return true;

        var normalizedPattern = pattern.Split(';', 2, StringSplitOptions.TrimEntries)[0];
        if (mediaType.Equals(normalizedPattern, StringComparison.OrdinalIgnoreCase))
            return true;

        if (normalizedPattern.EndsWith("/*", StringComparison.Ordinal))
            return mediaType.StartsWith(normalizedPattern[..^1], StringComparison.OrdinalIgnoreCase);

        if (normalizedPattern.Contains('*', StringComparison.Ordinal))
        {
            var parts = normalizedPattern.Split('*', 2);
            return mediaType.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase) &&
                mediaType.EndsWith(parts[1], StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static string BuildUnsupportedContentTypeReason(string? contentType)
    {
        return string.IsNullOrWhiteSpace(contentType)
            ? "Content type is not configured for payload capture"
            : $"Content type '{contentType}' is not configured for payload capture";
    }

    private async Task<LimitedPayload> ReadInTimeAsync(HttpContext context, PayloadArrival room)
    {
        using var tooLong = new CancellationTokenSource(TimeSpan.FromSeconds(_options.BodyArrivalSeconds), _timeProvider);
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(tooLong.Token, context.RequestAborted);
        try
        {
            return await ReadStreamAsync(context.Request.Body, _options.MaxPayloadBytes, context.Request.ContentLength, room, ended.Token);
        }
        catch (OperationCanceledException) when (tooLong.IsCancellationRequested && !context.RequestAborted.IsCancellationRequested)
        {
            throw PayloadArchiveBusyException.TooSlow();
        }
    }

    private static async Task<LimitedPayload> ReadStreamAsync(Stream stream, int maxBytes, long? knownLengthBytes, PayloadArrival room, CancellationToken cancellationToken)
    {
        if (!stream.CanRead)
            return new LimitedPayload(string.Empty, false, knownLengthBytes, 0);

        var readLimit = checked(maxBytes + 1);
        var buffer = new byte[Math.Min(8192, readLimit)];
        long bytesRead = 0;
        await using var captured = new MemoryStream(Math.Min(maxBytes, 8192));

        while (bytesRead < readLimit)
        {
            var bytesRemainingBeforeTruncationMarker = (int)Math.Min(buffer.Length, readLimit - bytesRead);
            var read = await stream.ReadAsync(buffer.AsMemory(0, bytesRemainingBeforeTruncationMarker), cancellationToken);
            if (read == 0)
                break;

            bytesRead += read;
            if (bytesRead > PayloadMemoryBudget.Large && !room.Hold(Math.Min(bytesRead, maxBytes)))
                throw new PayloadArchiveBusyException();
            var captureRemaining = maxBytes - captured.Length;
            if (captureRemaining > 0)
            {
                var captureCount = (int)Math.Min(read, captureRemaining);
                await captured.WriteAsync(buffer.AsMemory(0, captureCount), cancellationToken);
            }
        }

        var truncated = bytesRead > maxBytes || knownLengthBytes > maxBytes;
        var payloadSizeBytes = knownLengthBytes ?? (truncated ? null : bytesRead);
        return new LimitedPayload(Encoding.UTF8.GetString(captured.ToArray()), truncated, payloadSizeBytes, (int)captured.Length);
    }

    private sealed record LimitedPayload(
        string Value,
        bool Truncated,
        long? PayloadSizeBytes,
        int CapturedPayloadBytes);

    private sealed class BoundedCaptureStream : Stream
    {
        private readonly Stream _inner;
        private readonly int _maxCapturedBytes;
        private readonly MemoryStream _captured;

        public BoundedCaptureStream(Stream inner, int maxCapturedBytes)
        {
            _inner = inner;
            _maxCapturedBytes = maxCapturedBytes;
            _captured = new MemoryStream(Math.Min(maxCapturedBytes, 8192));
        }

        public long TotalBytesWritten { get; private set; }
        public int CapturedBytes => (int)_captured.Length;
        public bool Truncated => TotalBytesWritten > _maxCapturedBytes;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public string GetCapturedPayload()
        {
            return Encoding.UTF8.GetString(_captured.ToArray());
        }

        public override void Flush()
        {
            _inner.Flush();
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            return _inner.FlushAsync(cancellationToken);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Capture(buffer.AsSpan(offset, count));
            _inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Capture(buffer);
            _inner.Write(buffer);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Capture(buffer.Span);
            await _inner.WriteAsync(buffer, cancellationToken);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Capture(buffer.AsSpan(offset, count));
            return _inner.WriteAsync(buffer, offset, count, cancellationToken);
        }

        private void Capture(ReadOnlySpan<byte> buffer)
        {
            TotalBytesWritten += buffer.Length;
            var remaining = _maxCapturedBytes - _captured.Length;
            if (remaining <= 0)
                return;

            _captured.Write(buffer[..Math.Min(buffer.Length, (int)remaining)]);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _captured.Dispose();

            base.Dispose(disposing);
        }
    }
}
