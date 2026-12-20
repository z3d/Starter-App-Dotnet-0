namespace StarterApp.Application.Infrastructure.Identity;

internal sealed class CurrentUserAccessor : ICurrentUser
{
    private CurrentUser _currentUser = CurrentUser.Anonymous;

    public bool IsAuthenticated => _currentUser.IsAuthenticated;

    public string Subject => _currentUser.Subject;

    public string Issuer => _currentUser.Issuer;

    public AuthenticatedPrincipalType PrincipalType => _currentUser.PrincipalType;

    public string TenantId => _currentUser.TenantId;

    public IReadOnlySet<string> Scopes => _currentUser.Scopes;

    public IReadOnlySet<string> AuthenticationMethods => _currentUser.AuthenticationMethods;

    public IReadOnlySet<string> Roles => _currentUser.Roles;

    public void Set(CurrentUser currentUser)
    {
        _currentUser = currentUser;
    }

    public bool HasScope(string scope)
    {
        return _currentUser.HasScope(scope);
    }

    public bool HasAuthenticationMethod(string authenticationMethod)
    {
        return _currentUser.HasAuthenticationMethod(authenticationMethod);
    }

    public bool HasRole(string role)
    {
        return _currentUser.HasRole(role);
    }
}
