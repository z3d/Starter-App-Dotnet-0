namespace StarterApp.Application.Infrastructure.Identity;

public sealed class IdentityIssuersOptions
{
    public const string IssuersSection = "Identity:Issuers";

    public const string DefaultIssuerSetting = "Identity:DefaultIssuer";

    public Dictionary<string, IdentityIssuerOptions> Issuers { get; set; } = new(StringComparer.Ordinal);

    public string? DefaultIssuer { get; set; }
}
