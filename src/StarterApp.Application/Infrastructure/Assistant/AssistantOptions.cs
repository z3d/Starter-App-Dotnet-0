namespace StarterApp.Application.Infrastructure.Assistant;

public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    public bool Enabled { get; set; }
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Effort { get; set; } = "low";
    public int MaxTokens { get; set; } = 4096;

    // The web client gives a write 45 seconds (docs/DECISIONS.md, "Outages and slow networks"); the route keeps ten of them.
    public int TurnTimeoutSeconds { get; set; } = 35;

    public bool PrimaryInterface { get; set; }

    public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Model);
}
