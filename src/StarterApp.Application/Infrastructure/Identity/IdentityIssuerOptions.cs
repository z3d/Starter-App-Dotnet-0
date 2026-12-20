namespace StarterApp.Application.Infrastructure.Identity;

public sealed class IdentityIssuerOptions
{
    public string? DisplayName { get; set; }

    public string? Authority { get; set; }

    public string? MetadataAddress { get; set; }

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

    public List<string>? MfaValues { get; set; }

    // Where the roles are ("roles" unless set), for an issuer whose tokens name them in another claim.
    public List<string>? RoleClaims { get; set; }

    // Unset means true for the default issuer and false for every other one.
    public bool? GrantsElevatedScopes { get; set; }

    // Unset means true for the default issuer and false for every other one.
    public bool? GrantsStaffRoles { get; set; }

    public IdentityIssuerSessionOptions Session { get; set; } = new();
}
