using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace StarterApp.Application.Infrastructure.Identity;

// One bearer scheme per issuer, each with only its own discovery document, signing keys and audience. Never pool them in one handler.
internal sealed class IssuerBearerOptionsSetup : IConfigureNamedOptions<JwtBearerOptions>
{
    private readonly IdentityIssuers _issuers;

    public IssuerBearerOptionsSetup(IdentityIssuers issuers)
    {
        _issuers = issuers;
    }

    public void Configure(JwtBearerOptions options) => Configure(Options.DefaultName, options);

    public void Configure(string? name, JwtBearerOptions bearer)
    {
        if (_issuers.ForScheme(name) is not { } issuer)
            return;

        var identity = issuer.Options;
        if (!string.IsNullOrWhiteSpace(identity.Authority))
            bearer.Authority = identity.Authority;
        if (!string.IsNullOrWhiteSpace(identity.MetadataAddress))
        {
            bearer.MetadataAddress = identity.MetadataAddress;
            // The discovery document fetched from the internal hostname still names the public issuer.
            bearer.TokenValidationParameters.ValidIssuer = issuer.ExpectedTokenIssuer;
        }
        if (!string.IsNullOrWhiteSpace(identity.Issuer))
            bearer.TokenValidationParameters.ValidIssuer = identity.Issuer;
        bearer.RequireHttpsMetadata = identity.RequireHttpsMetadata;
        // Without this, the handler renames sub, tid, scope and amr, and JwtIdentityMiddleware cannot find them.
        bearer.MapInboundClaims = false;
        // Not saving the token stops GetTokenAsync("access_token") from handing it back to application code.
        bearer.SaveToken = false;
        bearer.TokenValidationParameters.ValidAlgorithms = JwtIdentityOptions.AllowedSigningAlgorithms;
        bearer.TokenValidationParameters.ValidateAudience = true;
        bearer.TokenValidationParameters.ValidAudience = identity.Audience;
        bearer.TokenValidationParameters.ValidateIssuer = true;
        bearer.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(identity.ClockSkewSeconds);
        bearer.TokenValidationParameters.NameClaimType = "sub";
        // JwtIdentityMiddleware reads which issuer validated the token from this, never from a claim.
        bearer.TokenValidationParameters.AuthenticationType = issuer.SchemeName;
        bearer.Events ??= new JwtBearerEvents();
        bearer.Events.OnAuthenticationFailed = IdentityProviderOutage.OnAuthenticationFailed;
        bearer.Events.OnChallenge = IdentityProviderOutage.OnChallenge;
    }
}
