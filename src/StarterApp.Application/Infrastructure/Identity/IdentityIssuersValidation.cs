using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace StarterApp.Application.Infrastructure.Identity;

internal sealed partial class IdentityIssuersValidation : IValidateOptions<IdentityIssuersOptions>
{
    // Lower case only: configuration keys ignore case, so "Staff" from one source and "staff" from another would silently merge.
    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,31}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IssuerName();

    internal static readonly string[] SingleIssuerSettings =
    [
        "Identity:Authority", "Identity:MetadataAddress", "Identity:Audience", "Identity:RequireHttpsMetadata",
        "Identity:ClockSkewSeconds", "Identity:StepUpAcrValues",
        "Identity:Session:ClientId", "Identity:Session:ClientSecret", "Identity:Session:Scope",
        "Identity:Session:Audience", "Identity:Session:Organization",
    ];

    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;

    public IdentityIssuersValidation(IConfiguration configuration, IHostEnvironment environment)
    {
        _configuration = configuration;
        _environment = environment;
    }

    public static bool UsesIssuerList(IConfiguration configuration) =>
        configuration.GetSection(IdentityIssuersOptions.IssuersSection).GetChildren().Any();

    public ValidateOptionsResult Validate(string? name, IdentityIssuersOptions options)
    {
        var failures = new List<string>();

        if (!UsesIssuerList(_configuration))
        {
            if (!string.IsNullOrWhiteSpace(options.DefaultIssuer))
                failures.Add($"{IdentityIssuersOptions.DefaultIssuerSetting} names an issuer, but {IdentityIssuersOptions.IssuersSection} lists none; remove it or move the Identity settings into {IdentityIssuersOptions.IssuersSection}:<name>.");
            return Result(failures);
        }

        foreach (var setting in SingleIssuerSettings.Where(IsSet))
            failures.Add($"{setting} is a single-issuer setting, and {IdentityIssuersOptions.IssuersSection} is set too; move it into {IdentityIssuersOptions.IssuersSection}:<name>.");

        foreach (var raw in RawIssuerNames().Where(raw => !IssuerName().IsMatch(raw)))
            failures.Add($"{IdentityIssuersOptions.IssuersSection}:{raw}: an issuer name is lower-case letters, digits and hyphens, at most 32 characters, starting with a letter.");

        var defaultName = IdentityIssuers.DefaultIssuerName(options);
        if (defaultName is null)
            failures.Add($"{IdentityIssuersOptions.DefaultIssuerSetting} is required when {IdentityIssuersOptions.IssuersSection} lists more than one issuer: it names the issuer whose subjects are stored as they are.");
        else if (!options.Issuers.ContainsKey(defaultName))
            failures.Add($"{IdentityIssuersOptions.DefaultIssuerSetting} is '{defaultName}', which is not an issuer under {IdentityIssuersOptions.IssuersSection}.");

        foreach (var (issuerName, issuer) in options.Issuers)
            ValidateIssuer($"{IdentityIssuersOptions.IssuersSection}:{issuerName}", issuer, isDefault: issuerName == defaultName, failures);

        foreach (var group in options.Issuers
                     .Where(pair => !string.IsNullOrWhiteSpace(pair.Value.Authority))
                     .GroupBy(pair => pair.Value.Authority!.TrimEnd('/'), StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Count() > 1))
            failures.Add($"{string.Join(" and ", group.Select(pair => $"{IdentityIssuersOptions.IssuersSection}:{pair.Key}:Authority"))} are the same authority; one issuer is one entry.");

        foreach (var group in options.Issuers
                     .Select(pair => (pair.Key, Expected: string.IsNullOrWhiteSpace(pair.Value.Issuer) ? pair.Value.Authority : pair.Value.Issuer))
                     .Where(pair => !string.IsNullOrWhiteSpace(pair.Expected))
                     .GroupBy(pair => pair.Expected!.TrimEnd('/'), StringComparer.Ordinal)
                     .Where(group => group.Count() > 1))
            failures.Add($"{string.Join(" and ", group.Select(pair => $"{IdentityIssuersOptions.IssuersSection}:{pair.Key}"))} expect the same token issuer '{group.Key}'; a token could not be told apart.");

        if (options.Issuers.Values.Any(issuer => issuer.Session.Enabled) && !WebOriginIsValid())
            failures.Add("Identity:Session:WebOrigin must be the web app's origin (https, or http on this machine in Development) when an issuer has a Session:ClientId.");

        if (options.Issuers.Values.Any(issuer => issuer.Session.Enabled) && !DevelopmentLike())
        {
            if (string.IsNullOrWhiteSpace(_configuration["Identity:Session:KeyRing:BlobUri"]))
                failures.Add("Identity:Session:KeyRing:BlobUri is required outside Development or Testing when an issuer has a Session:ClientId: the key ring that encrypts the sessions must be shared by every replica and survive a restart.");
            if (string.IsNullOrWhiteSpace(_configuration["Identity:Session:KeyRing:KeyVaultKeyUri"]))
                failures.Add("Identity:Session:KeyRing:KeyVaultKeyUri is required outside Development or Testing when an issuer has a Session:ClientId: the key ring that encrypts the sessions must itself be encrypted by a key the application cannot export.");
        }

        return Result(failures);
    }

    private void ValidateIssuer(string path, IdentityIssuerOptions issuer, bool isDefault, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(issuer.Audience))
            failures.Add($"{path}:Audience is required: a token for another API must not be accepted.");

        if (string.IsNullOrWhiteSpace(issuer.Authority) && !DevelopmentLike())
            failures.Add($"{path}:Authority is required outside Development or Testing environments.");

        if (!isDefault && string.IsNullOrWhiteSpace(issuer.Authority) && string.IsNullOrWhiteSpace(issuer.Issuer))
            failures.Add($"{path} needs Authority or Issuer: without one, none of its tokens can be told apart from the default issuer's.");

        if (!issuer.RequireHttpsMetadata && !DevelopmentLike())
            failures.Add($"{path}:RequireHttpsMetadata=false is only allowed in Development or Testing environments.");

        if (!string.IsNullOrWhiteSpace(issuer.Authority) && !AuthorityIsWellFormed(issuer.Authority, issuer.RequireHttpsMetadata))
            failures.Add($"{path}:Authority must be an absolute http(s) URI, and https unless {path}:RequireHttpsMetadata is false.");

        if (issuer.ClockSkewSeconds is < 0 or > 300)
            failures.Add($"{path}:ClockSkewSeconds must be between 0 and 300.");

        if (!string.IsNullOrWhiteSpace(issuer.TenantClaim) && !string.IsNullOrWhiteSpace(issuer.TenantId))
            failures.Add($"{path} sets both TenantClaim and TenantId; the tenant comes from one of them.");

        if (issuer.Session.Enabled && !issuer.Session.Scopes.Contains("openid", StringComparer.Ordinal))
            failures.Add($"{path}:Session:Scope must include openid.");

        foreach (var (setting, value) in new[]
                 {
                     ("Authority", issuer.Authority), ("MetadataAddress", issuer.MetadataAddress), ("Issuer", issuer.Issuer),
                     ("Audience", issuer.Audience), ("Session:ClientId", issuer.Session.ClientId), ("Session:ClientSecret", issuer.Session.ClientSecret),
                     ("Session:Audience", issuer.Session.Audience), ("Session:Organization", issuer.Session.Organization),
                 }.Where(pair => pair.Item2 is not null && pair.Item2.Contains("REPLACE-ME", StringComparison.OrdinalIgnoreCase)))
            failures.Add($"{path}:{setting} still holds a REPLACE-ME placeholder; set it as an app setting before starting.");
    }

    // appsettings.json ships the defaults of these two, which say nothing about an issuer.
    private bool IsSet(string setting) => _configuration[setting] switch
    {
        null or "" => false,
        var value when setting == "Identity:RequireHttpsMetadata" => !string.Equals(value, "true", StringComparison.OrdinalIgnoreCase),
        var value when setting == "Identity:ClockSkewSeconds" => value != "30",
        _ => true,
    };

    private IEnumerable<string> RawIssuerNames() =>
        _configuration is IConfigurationRoot root
            ? root.Providers.SelectMany(provider => provider.GetChildKeys([], IdentityIssuersOptions.IssuersSection)).Distinct(StringComparer.Ordinal)
            : _configuration.GetSection(IdentityIssuersOptions.IssuersSection).GetChildren().Select(child => child.Key);

    private bool WebOriginIsValid() =>
        Uri.TryCreate(_configuration["Identity:Session:WebOrigin"], UriKind.Absolute, out var origin) && origin.AbsolutePath == "/"
        && (origin.Scheme == Uri.UriSchemeHttps || (DevelopmentLike() && origin.IsLoopback));

    private bool DevelopmentLike() => _environment.IsDevelopment() || _environment.EnvironmentName == "Testing";

    internal static bool AuthorityIsWellFormed(string authority, bool requireHttpsMetadata) =>
        Uri.TryCreate(authority, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && !requireHttpsMetadata));

    private static ValidateOptionsResult Result(List<string> failures) =>
        failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
}
