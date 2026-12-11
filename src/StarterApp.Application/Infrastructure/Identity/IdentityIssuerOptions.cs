namespace StarterApp.Application.Infrastructure.Identity;

// One entry of Identity:Issuers:<name>. Every setting the single issuer has under Identity, plus how its claims map.
public sealed class IdentityIssuerOptions
{
    public string? DisplayName { get; set; }

    public string? Authority { get; set; }

    public string? MetadataAddress { get; set; }

    // The iss its tokens carry, when that is not Authority.
    public string? Issuer { get; set; }

    public string? Audience { get; set; }

    public bool RequireHttpsMetadata { get; set; } = true;

    public int ClockSkewSeconds { get; set; } = 30;

    public string? StepUpAcrValues { get; set; }

    // Where the tenant comes from: the claim named here ("tid" when neither is set), or one fixed tenant for every token of this issuer.
    public string? TenantClaim { get; set; }

    public string? TenantId { get; set; }

    public List<string>? ScopeClaims { get; set; }

    public List<string>? AuthenticationMethodClaims { get; set; }

    // A value in one of AuthenticationMethodClaims that proves a second factor; the template's requirement is then met.
    public List<string>? MfaValues { get; set; }

    public IdentityIssuerSessionOptions Session { get; set; } = new();
}
