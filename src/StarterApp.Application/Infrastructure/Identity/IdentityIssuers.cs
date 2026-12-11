using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Application.Infrastructure.Identity;

// The issuers the API trusts, read once from Identity:Issuers or, for a project with one issuer, from the flat Identity settings.
public sealed class IdentityIssuers
{
    public const string DefaultName = "default";

    public const string DefaultScheme = JwtBearerDefaults.AuthenticationScheme;

    public const string ForwardingScheme = "BearerByIssuer";

    private readonly Dictionary<string, IdentityIssuer> _byName;
    private readonly Dictionary<string, IdentityIssuer> _byScheme;

    public IdentityIssuers(IOptions<IdentityIssuersOptions> issuers, IOptions<JwtIdentityOptions> flat, IOptions<BrowserSessionOptions> flatSession)
    {
        var configured = issuers.Value;
        All = configured.Issuers.Count == 0
            ? [new IdentityIssuer(DefaultName, isDefault: true, FromFlat(flat.Value, flatSession.Value))]
            : [.. configured.Issuers
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new IdentityIssuer(pair.Key, string.Equals(pair.Key, DefaultIssuerName(configured), StringComparison.Ordinal), pair.Value))];
        Default = All.Single(issuer => issuer.IsDefault);
        _byName = All.ToDictionary(issuer => issuer.Name, StringComparer.Ordinal);
        _byScheme = All.ToDictionary(issuer => issuer.SchemeName, StringComparer.Ordinal);
    }

    public IReadOnlyList<IdentityIssuer> All { get; }

    public IdentityIssuer Default { get; }

    public bool AnySession => All.Any(issuer => issuer.Session.Enabled);

    public IdentityIssuer? Find(string? name) =>
        name is not null && _byName.TryGetValue(name, out var issuer) ? issuer : null;

    public IdentityIssuer? ForScheme(string? scheme) =>
        scheme is not null && _byScheme.TryGetValue(scheme, out var issuer) ? issuer : null;

    // Only chooses which issuer's handler validates the token; the claim is trusted for nothing else.
    public string SchemeForTokenIssuer(string? tokenIssuer) =>
        All.FirstOrDefault(issuer => issuer.IssuedToken(tokenIssuer))?.SchemeName ?? Default.SchemeName;

    internal static string? DefaultIssuerName(IdentityIssuersOptions options) =>
        !string.IsNullOrWhiteSpace(options.DefaultIssuer) ? options.DefaultIssuer
        : options.Issuers.Count == 1 ? options.Issuers.Keys.Single()
        : null;

    private static IdentityIssuerOptions FromFlat(JwtIdentityOptions identity, BrowserSessionOptions session) => new()
    {
        Authority = identity.Authority,
        MetadataAddress = identity.MetadataAddress,
        Audience = identity.Audience,
        RequireHttpsMetadata = identity.RequireHttpsMetadata,
        ClockSkewSeconds = identity.ClockSkewSeconds,
        StepUpAcrValues = identity.StepUpAcrValues,
        Session = new IdentityIssuerSessionOptions
        {
            ClientId = session.ClientId,
            ClientSecret = session.ClientSecret,
            Scope = session.Scope,
            Audience = session.Audience,
            Organization = session.Organization,
        },
    };
}
