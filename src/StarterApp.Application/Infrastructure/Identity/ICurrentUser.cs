namespace StarterApp.Application.Infrastructure.Identity;

public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    // Unique across issuers: the default issuer's sub as it is, any other issuer's as "<issuer>#<sub>".
    string Subject { get; }

    // The configured name of the issuer whose scheme validated the token; empty for the worker acting as a stored owner.
    string Issuer { get; }

    AuthenticatedPrincipalType PrincipalType { get; }

    string TenantId { get; }

    IReadOnlySet<string> Scopes { get; }

    IReadOnlySet<string> AuthenticationMethods { get; }

    // The token's roles, less any staff role its issuer is not set to grant (StaffRoles, GrantsStaffRoles).
    IReadOnlySet<string> Roles { get; }

    bool HasScope(string scope);

    bool HasAuthenticationMethod(string authenticationMethod);

    bool HasRole(string role);
}
