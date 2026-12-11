using Microsoft.IdentityModel.JsonWebTokens;

namespace StarterApp.Application.Infrastructure.Identity;

// Reads the unvalidated iss only to pick the scheme; that scheme then validates the whole token against its own issuer's keys.
// No token, an unreadable one or an unknown issuer goes to the default issuer's scheme, which refuses it exactly as it always has.
internal static class IssuerSchemeSelector
{
    private const string BearerPrefix = "Bearer ";

    public static string Select(HttpContext context)
    {
        var issuers = context.RequestServices.GetRequiredService<IdentityIssuers>();
        if (issuers.All.Count == 1)
            return issuers.Default.SchemeName;

        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return issuers.Default.SchemeName;

        var token = header[BearerPrefix.Length..].Trim();
        var handler = new JsonWebTokenHandler();
        if (!handler.CanReadToken(token))
            return issuers.Default.SchemeName;

        try
        {
            return issuers.SchemeForTokenIssuer(handler.ReadJsonWebToken(token).Issuer);
        }
        catch (Exception ex) when (ex is ArgumentException or Microsoft.IdentityModel.Tokens.SecurityTokenException)
        {
            return issuers.Default.SchemeName;
        }
    }
}
