using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;

namespace StarterApp.Application.Infrastructure.Identity;

// The only place that sets ICurrentUser. Nothing after it reads HttpContext.User, and a convention test checks that.
internal sealed class JwtIdentityMiddleware
{
    private readonly RequestDelegate _next;

    public JwtIdentityMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, CurrentUserAccessor currentUserAccessor)
    {
        var user = context.User.Identity?.IsAuthenticated == true ? Map(context, context.User) : null;
        if (user is null)
        {
            await _next(context);
            return;
        }

        currentUserAccessor.Set(user);
        Activity.Current?.SetTag("tenant.id", user.TenantId);
        using (Serilog.Context.LogContext.PushProperty("TenantId", user.TenantId))
            await _next(context);
    }

    private static CurrentUser? Map(HttpContext context, ClaimsPrincipal principal)
    {
        var issuers = context.RequestServices?.GetService<IdentityIssuers>();
        var issuer = issuers is null
            ? OnlyIssuer
            : issuers.ForScheme(context.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Ticket?.AuthenticationScheme)
              ?? issuers.ForScheme(principal.Identity?.AuthenticationType);
        if (issuer is null)
            return null;

        // A browser session's token must come from the issuer the session signed in with.
        if (Session.BrowserSessionMiddleware.CurrentSession(context) is { } session && (session.Issuer ?? issuers?.Default.Name ?? issuer.Name) != issuer.Name)
            return null;

        // A token without sub or a tenant gives no identity at all, rather than rows stamped with an empty owner.
        var subject = principal.FindFirstValue("sub");
        var tenantId = string.IsNullOrWhiteSpace(issuer.Options.TenantId) ? principal.FindFirstValue(issuer.TenantClaim) : issuer.Options.TenantId;
        if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(tenantId))
            return null;

        // The default issuer's subjects are stored as they are, so one that looks like another issuer's would become that person.
        if (issuer.IsDefault && issuers is not null && issuers.All.Any(other => !other.IsDefault && subject.StartsWith(other.SubjectPrefix, StringComparison.Ordinal)))
            return null;

        // pty is an optional claim the deployer can add to mark a service caller. Anything else, including no claim, means User.
        var principalType = string.Equals(principal.FindFirstValue("pty"), nameof(AuthenticatedPrincipalType.Service), StringComparison.Ordinal)
            ? AuthenticatedPrincipalType.Service
            : AuthenticatedPrincipalType.User;

        var authenticationMethods = ReadMultiValueClaim(principal, [.. issuer.AuthenticationMethodClaims]);
        if (authenticationMethods.Any(method => issuer.MfaValues.Contains(method, StringComparer.Ordinal)))
            authenticationMethods.Add(TwoFactorEndpointFilter.RequiredAuthenticationMethod);

        var scopes = ReadMultiValueClaim(principal, [.. issuer.ScopeClaims]);
        if (!issuer.GrantsElevatedScopes)
            scopes.RemoveAll(ElevatedScopes.All.Contains);

        // A customer issuer's own roles pass; a staff role passes only from an issuer set to grant staff roles.
        var roles = ReadMultiValueClaim(principal, [.. issuer.RoleClaims]);
        if (!issuer.GrantsStaffRoles)
            roles.RemoveAll(StaffRoles.All.Contains);

        return new CurrentUser(
            issuer.QualifySubject(subject),
            principalType,
            tenantId,
            scopes,
            authenticationMethods,
            roles,
            issuer.Name);
    }

    private static readonly IdentityIssuer OnlyIssuer = new(IdentityIssuers.DefaultName, isDefault: true, new IdentityIssuerOptions());

    // Entra sends scopes as a space-separated scp claim, Keycloak as scope. An array claim arrives either repeated or as one JSON array.
    private static List<string> ReadMultiValueClaim(ClaimsPrincipal principal, params string[] claimTypes)
    {
        var values = new List<string>();

        foreach (var claim in principal.Claims.Where(claim => claimTypes.Contains(claim.Type, StringComparer.Ordinal)))
        {
            if (claim.Value.StartsWith('['))
            {
                try
                {
                    values.AddRange(JsonSerializer.Deserialize<string[]>(claim.Value) ?? []);
                    continue;
                }
                catch (JsonException)
                {
                }
            }

            values.AddRange(claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        return values;
    }
}
