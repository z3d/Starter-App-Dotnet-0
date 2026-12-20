namespace StarterApp.Application.Infrastructure.Identity;

public sealed class IdentityIssuer
{
    public const char SubjectSeparator = '#';

    private static readonly string[] DefaultScopeClaims = ["scp", "scope"];
    private static readonly string[] DefaultAuthenticationMethodClaims = ["amr"];
    private static readonly string[] DefaultMfaValues = [TwoFactorEndpointFilter.RequiredAuthenticationMethod];
    private static readonly string[] DefaultRoleClaims = ["roles"];

    public IdentityIssuer(string name, bool isDefault, IdentityIssuerOptions options)
    {
        Name = name;
        IsDefault = isDefault;
        Options = options;
        SchemeName = isDefault ? IdentityIssuers.DefaultScheme : $"{IdentityIssuers.DefaultScheme}.{name}";
        ScopeClaims = options.ScopeClaims is { Count: > 0 } scopes ? [.. scopes] : DefaultScopeClaims;
        AuthenticationMethodClaims = options.AuthenticationMethodClaims is { Count: > 0 } methods ? [.. methods] : DefaultAuthenticationMethodClaims;
        MfaValues = options.MfaValues is { Count: > 0 } mfa ? [.. mfa] : DefaultMfaValues;
        RoleClaims = options.RoleClaims is { Count: > 0 } roles ? [.. roles] : DefaultRoleClaims;
    }

    public string Name { get; }

    public bool IsDefault { get; }

    public string SchemeName { get; }

    public IdentityIssuerOptions Options { get; }

    public string DisplayName => string.IsNullOrWhiteSpace(Options.DisplayName) ? Name : Options.DisplayName;

    public IdentityIssuerSessionOptions Session => Options.Session;

    public string? ExpectedTokenIssuer => string.IsNullOrWhiteSpace(Options.Issuer) ? Options.Authority : Options.Issuer;

    public string TenantClaim => string.IsNullOrWhiteSpace(Options.TenantClaim) ? "tid" : Options.TenantClaim;

    public IReadOnlyList<string> ScopeClaims { get; }

    public IReadOnlyList<string> AuthenticationMethodClaims { get; }

    public IReadOnlyList<string> MfaValues { get; }

    public IReadOnlyList<string> RoleClaims { get; }

    public bool GrantsElevatedScopes => Options.GrantsElevatedScopes ?? IsDefault;

    public bool GrantsStaffRoles => Options.GrantsStaffRoles ?? IsDefault;

    public string SubjectPrefix => IsDefault ? string.Empty : Name + SubjectSeparator;

    public string QualifySubject(string subject) => SubjectPrefix + subject;

    public bool IssuedToken(string? tokenIssuer) =>
        ExpectedTokenIssuer is { Length: > 0 } expected && tokenIssuer is { Length: > 0 }
        && string.Equals(expected.TrimEnd('/'), tokenIssuer.TrimEnd('/'), StringComparison.Ordinal);
}
