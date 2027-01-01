using System.ComponentModel.DataAnnotations;

namespace StarterApp.ServiceDefaults.Payloads;

public class PayloadCaptureOptions
{
    public bool Enabled { get; set; } = true;

    public bool RequireArchiveStore { get; set; }

    // HTTP stays FailOpen. The AppHost sets the Service Bus channel to FailClosed, and the outbox pauses until capture succeeds.
    public PayloadCaptureFailureMode HttpFailureMode { get; set; } = PayloadCaptureFailureMode.FailOpen;

    public PayloadCaptureFailureMode ServiceBusFailureMode { get; set; } = PayloadCaptureFailureMode.FailOpen;

    public PayloadCaptureFailureMode ArtifactFailureMode { get; set; } = PayloadCaptureFailureMode.FailOpen;

    public PayloadCaptureFailureMode FailureModeFor(string? channel)
    {
        if (string.Equals(channel, PayloadCaptureChannels.Http, StringComparison.OrdinalIgnoreCase))
            return HttpFailureMode;
        if (string.Equals(channel, PayloadCaptureChannels.Artifact, StringComparison.OrdinalIgnoreCase))
            return ArtifactFailureMode;
        return ServiceBusFailureMode;
    }

    [Required, MinLength(1)]
    public string ContainerName { get; set; } = "payload-observability";

    public string? ConnectionString { get; set; }
    public string? AccountUri { get; set; }

    [Required, MinLength(1)]
    public string ArchivePrefix { get; set; } = "archive";

    [Required, MinLength(1)]
    public string AuditPrefix { get; set; } = "audit";

    [Required, MinLength(1)]
    public string EntityIndexPrefix { get; set; } = "entity-index";

    [Range(1, 3650)]
    public int RetentionDays { get; set; } = 30;

    // Must fit inside the Consumption plan's 5 minute functionTimeout. Raise both together in host.json.
    [Range(1, 3600)]
    public int CleanupTimeBudgetSeconds { get; set; } = 300;

    [Range(1, 104_857_600)]
    public int MaxPayloadBytes { get; set; } = 1_048_576;

    // The memory that all captures of a process may hold together, the background queue's beside it. Left out, it is a quarter of what the process may use.
    [Range(16L << 20, 1L << 40)]
    public long? MemoryBudgetBytes { get; set; }

    // How long a request with a large body waits for room in that budget before it is refused. It is spent before the request starts, so keep it well under what a client waits for.
    [Range(1, 60)]
    public int LargeBodyWaitSeconds { get; set; } = 10;

    // How long the part of a body that is archived may take to arrive. What has come holds room meanwhile, and the server's own limit lets a megabyte take over an hour.
    [Range(5, 600)]
    public int BodyArrivalSeconds { get; set; } = 60;

    // Without a cap, a body stuffed with different *Id properties would fan out without limit.
    [Range(1, 4096)]
    public int MaxEntityReferences { get; set; } = PayloadEntityReferenceExtractor.DefaultMaxEntityReferences;

    [Range(1_048_576, 1_073_741_824)]
    public int BackgroundQueueMaxBytes { get; set; } = 32 * 1024 * 1024;

    [Range(1, 600)]
    public int BackgroundWriteTimeoutSeconds { get; set; } = 30;

    public string[] CapturedContentTypes { get; set; } =
    [
        "application/json",
        "application/*+json",
        "text/json",
        "text/plain"
    ];

    // Matched as substrings after normalising, so "ssn" also covers "ssnId".
    internal static readonly string[] DefaultSensitivePropertyNames =
    [
        "accountno",
        "accountnumber",
        "address",
        "authorization",
        "bankaccount",
        "birth",
        "bsb",
        "cookie",
        "dob",
        "email",
        "income",
        "license",
        "medicare",
        "mobile",
        "name",
        "national",
        "passport",
        "password",
        "phone",
        "salary",
        "search",
        "secret",
        "set-cookie",
        "ssn",
        "tax",
        "token"
    ];

    // Configured names are appended to these defaults by the binder, never in place of them.
    public string[] SensitivePropertyNames { get; set; } = DefaultSensitivePropertyNames;

    // The fields whose values a log line may show; every other field is masked. Defaults to the "keep" lines of payload-log-fields.txt.
    public string[] LogKeptFieldNames { get; set; } = PayloadLogFields.Kept;
}
