using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace StarterApp.ServiceDefaults.Payloads;

public sealed class PayloadCaptureSink : IPayloadCaptureSink
{
    private const string RedactedValue = "[REDACTED]";

    private static readonly Meter Meter = new(PayloadCaptureBackgroundQueue.MeterName);
    private static readonly Counter<long> Lost = Meter.CreateCounter<long>(
        "starterapp.payload_capture.records_lost",
        description: "Archive records that could not be written while what they are about went on (FailOpen), by channel and direction.");

    // A wait that somebody may ask about.
    private static readonly TimeSpan Noticed = TimeSpan.FromMilliseconds(100);

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly IPayloadArchiveStore _store;
    private readonly IPayloadRedactor _redactor;
    private readonly TimeProvider _timeProvider;
    private readonly PayloadCaptureOptions _options;
    private readonly ILogger<PayloadCaptureSink> _logger;
    private readonly PayloadCaptureBackgroundQueue? _backgroundQueue;
    private readonly PayloadMemoryBudget _budget;

    public PayloadCaptureSink(
        IPayloadArchiveStore store,
        IPayloadRedactor redactor,
        TimeProvider timeProvider,
        IOptions<PayloadCaptureOptions> options,
        ILogger<PayloadCaptureSink> logger,
        PayloadCaptureBackgroundQueue? backgroundQueue = null,
        PayloadMemoryBudget? budget = null)
    {
        _store = store;
        _redactor = redactor;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
        _backgroundQueue = backgroundQueue;
        _budget = budget ?? PayloadMemoryBudget.Shared;
    }

    public async Task<PayloadCaptureRecord?> CaptureAsync(PayloadCaptureRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_options.Enabled)
            return null;

        if (_store is NullPayloadArchiveStore)
        {
            _logger.LogWarning(
                "Skipped {Direction} {Channel} payload capture for {Operation} with correlation {CorrelationId}: no payload archive store is configured",
                request.Direction,
                request.Channel,
                OneLine(request.Operation),
                CorrelationContext.Sanitize(request.CorrelationId ?? CorrelationContext.GetOrCreate()));

            // A missing store must not quietly fail open. RequireArchiveStore checks this at start-up too, but the two settings can disagree.
            if (_options.FailureModeFor(request.Channel) == PayloadCaptureFailureMode.FailClosed)
                throw new InvalidOperationException(
                    $"Payload capture is FailClosed for channel '{request.Channel}', but no payload archive store is configured; refusing to proceed without an audit record.");

            return null;
        }

        // Held until the line is in the archive: what masking a body takes is less than what writing it takes.
        var (room, waited) = await RoomForAsync(request, cancellationToken);
        using (room)
            return await CaptureInItsRoomAsync(request, waited, cancellationToken);
    }

    // A store that is down, or anything else that goes wrong here: the channel's setting decides (FailureModeFor), and a record that is lost is counted and said in words that an alert looks for (docs/runbooks/scheduled-jobs.md, Alert rules).
    private async Task<PayloadCaptureRecord?> CaptureInItsRoomAsync(PayloadCaptureRequest request, TimeSpan waited, CancellationToken cancellationToken)
    {
        try
        {
            return await CaptureAsync(request, waited, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && _options.FailureModeFor(request.Channel) == PayloadCaptureFailureMode.FailOpen)
        {
            Lost.Add(1, new KeyValuePair<string, object?>("channel", request.Channel), new KeyValuePair<string, object?>("direction", request.Direction));
            _logger.LogError(ex,
                "Payload record lost: capture failed for {Direction} {Channel} {Operation} with correlation {CorrelationId}; continuing because FailureMode is FailOpen",
                request.Direction,
                request.Channel,
                OneLine(PayloadSecretMasker.MaskAddress(request.Operation)),
                CorrelationContext.Sanitize(request.CorrelationId ?? CorrelationContext.GetOrCreate()));
            return null;
        }
    }

    private async Task<PayloadCaptureRecord> CaptureAsync(PayloadCaptureRequest request, TimeSpan waited, CancellationToken cancellationToken)
    {
        request = MaskSecrets(request, waited);
        var timestampUtc = (request.TimestampUtc ?? _timeProvider.GetUtcNow()).ToUniversalTime();
        var correlationId = CorrelationContext.Sanitize(request.CorrelationId ?? CorrelationContext.GetOrCreate());
        var archiveBlobName = PayloadBlobNaming.BuildArchiveBlobName(timestampUtc, correlationId, _options.ArchivePrefix);
        var auditBlobName = PayloadBlobNaming.BuildAuditBlobName(timestampUtc, _options.AuditPrefix);
        var entityReferences = PayloadEntityReferenceExtractor.Extract(request, _options.MaxEntityReferences, _options.SensitivePropertyNames, out var entityReferencesTruncated);
        var capturedPayloadBytes = request.CapturedPayloadBytes == 0 && request.Payload.Length > 0
            ? Encoding.UTF8.GetByteCount(request.Payload)
            : request.CapturedPayloadBytes;
        var payloadSizeBytes = request.PayloadSizeBytes ?? capturedPayloadBytes;

        var archiveMetadata = BuildArchiveMetadata(request.Metadata);
        if (entityReferencesTruncated)
            archiveMetadata["entityReferencesTruncated"] = "true";

        var record = new PayloadCaptureRecord
        {
            OperationId = Guid.CreateVersion7().ToString("N"),
            TimestampUtc = timestampUtc,
            CorrelationId = correlationId,
            Direction = request.Direction,
            Channel = request.Channel,
            Operation = request.Operation,
            ContentType = request.ContentType,
            StatusCode = request.StatusCode,
            ArchiveBlobName = archiveBlobName,
            AuditBlobName = auditBlobName,
            PayloadSha256 = ComputeSha256(request.Payload),
            Payload = request.Payload,
            PayloadTruncated = request.PayloadTruncated,
            PayloadSizeBytes = payloadSizeBytes,
            CapturedPayloadBytes = capturedPayloadBytes,
            PayloadSkipReason = request.PayloadSkipReason,
            Metadata = archiveMetadata,
            EntityReferences = entityReferences.ToList()
        };

        // The durable record. This is the one write the channel's fail-open or fail-closed setting applies to.
        var line = JsonSerializer.Serialize(record, SerializerOptions);
        await _store.AppendLineAsync(archiveBlobName, line, cancellationToken);

        // Best effort. This is the busiest write in the system, and it must never fail a request or pause the outbox, even when the channel is FailClosed.
        if (_backgroundQueue is null)
            await AppendAuditBestEffortAsync(auditBlobName, line, request, cancellationToken);
        else
            _backgroundQueue.TryEnqueue(auditBlobName, line);

        var entityIndexBlobNames = request.DeferEntityIndex
            ? []
            : await WriteEntityIndexAsync(record, cancellationToken);

        var redactedPayload = RedactForLog(request);
        _logger.LogInformation(
            "Captured {Direction} {Channel} payload for {Operation} with correlation {CorrelationId}. ArchiveBlob: {ArchiveBlobName}. AuditBlob: {AuditBlobName}. EntityIndexBlobs: {EntityIndexBlobNames}. Truncated: {PayloadTruncated}. SkipReason: {PayloadSkipReason}. Payload: {RedactedPayload}",
            request.Direction,
            request.Channel,
            OneLine(request.Operation),
            correlationId,
            archiveBlobName,
            auditBlobName,
            entityIndexBlobNames.Count == 0 ? "(none)" : string.Join(",", entityIndexBlobNames),
            request.PayloadTruncated,
            OneLine(request.PayloadSkipReason ?? "(none)"),
            redactedPayload);

        return record;
    }

    public async Task IndexEntitiesAsync(PayloadCaptureRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!_options.Enabled || record.EntityReferences.Count == 0 || _store is NullPayloadArchiveStore)
            return;

        try
        {
            await WriteEntityIndexAsync(record, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && _options.FailureModeFor(record.Channel) == PayloadCaptureFailureMode.FailOpen)
        {
            _logger.LogError(ex,
                "Deferred entity-index write failed for {Direction} {Channel} {Operation} with correlation {CorrelationId}; continuing because FailureMode is FailOpen",
                record.Direction,
                record.Channel,
                OneLine(record.Operation),
                record.CorrelationId);
        }
    }

    private async Task<List<string>> WriteEntityIndexAsync(PayloadCaptureRecord record, CancellationToken cancellationToken)
    {
        // A FailClosed channel promises the index together with the record, so only FailOpen writes it in the background.
        var queue = _options.FailureModeFor(record.Channel) == PayloadCaptureFailureMode.FailOpen
            ? _backgroundQueue
            : null;

        var entityIndexBlobNames = new List<string>();
        foreach (var entityReference in record.EntityReferences)
        {
            var entityIndexBlobName = PayloadBlobNaming.BuildEntityIndexBlobName(record.TimestampUtc, entityReference, record.CorrelationId, _options.EntityIndexPrefix);
            var entityIndexRecord = new PayloadEntityIndexRecord
            {
                OperationId = record.OperationId,
                TimestampUtc = record.TimestampUtc,
                CorrelationId = record.CorrelationId,
                Direction = record.Direction,
                Channel = record.Channel,
                Operation = record.Operation,
                EntityType = entityReference.EntityType,
                EntityId = entityReference.EntityId,
                ArchiveBlobName = record.ArchiveBlobName,
                AuditBlobName = record.AuditBlobName,
                PayloadSha256 = record.PayloadSha256,
                Metadata = BuildEntityIndexMetadata(record.Metadata)
            };

            var entityIndexLine = JsonSerializer.Serialize(entityIndexRecord, SerializerOptions);
            if (queue is not null)
                queue.TryEnqueue(entityIndexBlobName, entityIndexLine);
            else
                await _store.AppendLineAsync(entityIndexBlobName, entityIndexLine, cancellationToken);
            entityIndexBlobNames.Add(entityIndexBlobName);
        }

        return entityIndexBlobNames;
    }

    private async Task AppendAuditBestEffortAsync(string auditBlobName, string line, PayloadCaptureRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await _store.AppendLineAsync(auditBlobName, line, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex,
                "Audit-stream append to {AuditBlobName} failed for {Direction} {Channel} {Operation}; the archive record is durable, continuing",
                auditBlobName,
                request.Direction,
                request.Channel,
                OneLine(request.Operation));
        }
    }

    // A base64 artifact is not text, and a run of its characters could pass for a card number.
    private static PayloadCaptureRequest MaskSecrets(PayloadCaptureRequest request, TimeSpan waited)
    {
        if (request.Metadata.TryGetValue("encoding", out var encoding) && encoding == "base64")
            return request;

        PayloadSecretMasker.TryMaskPayload(request.Payload, out var masked, out var leftOut, request.PayloadTruncated);
        var operation = PayloadSecretMasker.MaskAddress(request.Operation);
        var metadata = request.Metadata.ToDictionary(pair => pair.Key, pair => pair.Key is "path" or "queryString" ? PayloadSecretMasker.MaskAddress(pair.Value) : pair.Value);
        if (waited > TimeSpan.Zero)
            metadata["waitedForRoomMs"] = ((long)waited.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        if (leftOut is null && masked == request.Payload && operation == request.Operation && waited == TimeSpan.Zero && metadata.All(pair => pair.Value == request.Metadata[pair.Key]))
            return request;

        return new PayloadCaptureRequest
        {
            CorrelationId = request.CorrelationId,
            TimestampUtc = request.TimestampUtc,
            Direction = request.Direction,
            Channel = request.Channel,
            Operation = operation,
            ContentType = request.ContentType,
            Payload = masked,
            PayloadTruncated = request.PayloadTruncated,
            PayloadSizeBytes = request.PayloadSizeBytes ?? (request.CapturedPayloadBytes == 0 ? Encoding.UTF8.GetByteCount(request.Payload) : request.CapturedPayloadBytes),
            CapturedPayloadBytes = request.CapturedPayloadBytes == 0 ? Encoding.UTF8.GetByteCount(masked) : request.CapturedPayloadBytes,
            PayloadSkipReason = string.Join("; ", new[] { request.PayloadSkipReason, leftOut }.OfType<string>()) is { Length: > 0 } reason ? reason : null,
            StatusCode = request.StatusCode,
            Metadata = metadata,
            EntityReferences = request.EntityReferences,
            DeferEntityIndex = request.DeferEntityIndex
        };
    }

    private async Task<(IDisposable Room, TimeSpan Waited)> RoomForAsync(PayloadCaptureRequest request, CancellationToken cancellationToken)
    {
        var started = _timeProvider.GetTimestamp();
        var room = await _budget.TakeAsync(request.Payload.Length, request.MayBeRefused ? TimeSpan.FromSeconds(_options.LargeBodyWaitSeconds) : null, cancellationToken);
        var waited = _timeProvider.GetElapsedTime(started);
        if (room is not null && waited < Noticed)
            return (room, TimeSpan.Zero);

        _logger.LogWarning("A large {Direction} {Channel} payload waited {WaitedMs} ms for room in the capture's memory, and had it: {HadRoom}. Correlation {CorrelationId}",
            request.Direction, request.Channel, (long)waited.TotalMilliseconds, room is not null, CorrelationContext.Sanitize(request.CorrelationId ?? CorrelationContext.GetOrCreate()));
        return room is not null ? (room, waited) : throw new PayloadArchiveBusyException();
    }

    private string RedactForLog(PayloadCaptureRequest request)
    {
        try
        {
            return _redactor.Redact(request.Payload, request.ContentType);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex,
                "Payload redaction failed for {Direction} {Channel} {Operation}; suppressing payload in operational logs",
                request.Direction,
                request.Channel,
                OneLine(request.Operation));
            return "[payload redaction failed]";
        }
    }

    private Dictionary<string, string> BuildEntityIndexMetadata(Dictionary<string, string> metadata)
    {
        return metadata
            .Where(pair => !IsSensitiveMetadataKey(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    // A query string can carry a bearer token. Sensitive parameter values are masked here, and the entity index drops the query string altogether.
    private Dictionary<string, string> BuildArchiveMetadata(Dictionary<string, string> metadata)
    {
        return metadata.ToDictionary(
            pair => pair.Key,
            pair => pair.Key.Equals("queryString", StringComparison.OrdinalIgnoreCase)
                ? RedactSensitiveQueryStringValues(pair.Value)
                : pair.Value,
            StringComparer.Ordinal);
    }

    private string RedactSensitiveQueryStringValues(string queryString)
    {
        if (string.IsNullOrEmpty(queryString))
            return queryString;

        var hasLeadingQuestionMark = queryString.StartsWith('?');
        var body = hasLeadingQuestionMark ? queryString[1..] : queryString;
        if (body.Length == 0)
            return queryString;

        var pairs = body.Split('&');
        // An OAuth authorization response: its code is a credential, and the state beside it is the other half.
        var carriesCode = pairs.Any(pair => pair.StartsWith("code=", StringComparison.OrdinalIgnoreCase));
        for (var index = 0; index < pairs.Length; index++)
        {
            var pair = pairs[index];
            var separatorIndex = pair.IndexOf('=', StringComparison.Ordinal);
            if (separatorIndex <= 0)
                continue;

            var name = pair[..separatorIndex];
            if (IsSensitiveParameterName(name) || (carriesCode && (name.Equals("code", StringComparison.OrdinalIgnoreCase) || name.Equals("state", StringComparison.OrdinalIgnoreCase))))
                pairs[index] = string.Concat(name, "=", RedactedValue);
        }

        var rebuilt = string.Join('&', pairs);
        return hasLeadingQuestionMark ? string.Concat("?", rebuilt) : rebuilt;
    }

    private bool IsSensitiveParameterName(string name)
    {
        var decodedName = Uri.UnescapeDataString(name);
        return _options.SensitivePropertyNames.Any(sensitiveName => decodedName.Contains(sensitiveName, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsSensitiveMetadataKey(string key)
    {
        if (key.Equals("queryString", StringComparison.OrdinalIgnoreCase))
            return true;

        return _options.SensitivePropertyNames.Any(sensitiveName => key.Contains(sensitiveName, StringComparison.OrdinalIgnoreCase));
    }

    private static string ComputeSha256(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    // An operation is a request's method and path, which a caller writes; a line break in it would start a false log line.
    private static string OneLine(string value) =>
        value.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal);
}
