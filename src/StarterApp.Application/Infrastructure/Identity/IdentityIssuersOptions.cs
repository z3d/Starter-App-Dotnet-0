namespace StarterApp.Application.Infrastructure.Identity;

public sealed class IdentityIssuersOptions
{
    public const string IssuersSection = "Identity:Issuers";

    public const string DefaultIssuerSetting = "Identity:DefaultIssuer";

    public Dictionary<string, IdentityIssuerOptions> Issuers { get; set; } = new(StringComparer.Ordinal);

    // The issuer whose subjects are stored as they are; every other issuer's are stored as "<name>#<sub>".
    public string? DefaultIssuer { get; set; }
}
