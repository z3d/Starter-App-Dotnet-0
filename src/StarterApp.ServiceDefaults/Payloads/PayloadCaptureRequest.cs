namespace StarterApp.ServiceDefaults.Payloads;

public sealed class PayloadCaptureRequest
{
    public string? CorrelationId { get; init; }

    // Both halves of one HTTP exchange pass the same instant, so a request that crosses a minute lands in one archive blob.
    public DateTimeOffset? TimestampUtc { get; init; }
    public string Direction { get; init; } = string.Empty;
    public string Channel { get; init; } = string.Empty;
    public string Operation { get; init; } = string.Empty;
    public string? ContentType { get; init; }
    public string Payload { get; init; } = string.Empty;
    public bool PayloadTruncated { get; init; }
    public long? PayloadSizeBytes { get; init; }
    public int CapturedPayloadBytes { get; init; }
    public string? PayloadSkipReason { get; init; }
    public int? StatusCode { get; init; }
    public Dictionary<string, string> Metadata { get; init; } = [];
    public List<PayloadEntityReference> EntityReferences { get; init; } = [];

    // The record still lists its entity references. The index lines are written later, by IndexEntitiesAsync, once the caller is known.
    public bool DeferEntityIndex { get; init; }

    // Nothing has been done yet, so a large body that finds no place to be masked is refused (PayloadArchiveBusyException). What has been done already is masked without a place rather than left out.
    public bool MayBeRefused { get; init; }
}
