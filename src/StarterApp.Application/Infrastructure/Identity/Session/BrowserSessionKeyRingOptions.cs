namespace StarterApp.Application.Infrastructure.Identity.Session;

public sealed class BrowserSessionKeyRingOptions
{
    public const string SectionName = BrowserSessionOptions.SectionName + ":KeyRing";

    public string? BlobUri { get; set; }

    public string? KeyVaultKeyUri { get; set; }
}
