namespace StarterApp.Application.Infrastructure.Identity;

public static class IdentityEndpointExtensions
{
    public static RouteHandlerBuilder RequireScope(this RouteHandlerBuilder builder, string scope)
    {
        builder.WithMetadata(new ScopeRequiredMetadata(scope))
            .AddEndpointFilter<ScopeEndpointFilter>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return builder;
    }

    public static RouteHandlerBuilder SecuredBy2Fa(this RouteHandlerBuilder builder)
    {
        builder.WithMetadata(new TwoFactorRequiredMetadata(TwoFactorEndpointFilter.RequiredAuthenticationMethod))
            .AddEndpointFilter<TwoFactorEndpointFilter>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return builder;
    }

    // For a route or a group that is only for some issuers' users, such as staff; another issuer's valid token gets 403, not 401.
    public static RouteHandlerBuilder RequireIssuer(this RouteHandlerBuilder builder, params string[] issuers)
    {
        builder.WithMetadata(IssuerRequirement(issuers))
            .AddEndpointFilter<IssuerEndpointFilter>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return builder;
    }

    public static RouteGroupBuilder RequireIssuer(this RouteGroupBuilder builder, params string[] issuers)
    {
        builder.WithMetadata(IssuerRequirement(issuers))
            .AddEndpointFilter<IssuerEndpointFilter>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return builder;
    }

    private static IssuerRequiredMetadata IssuerRequirement(string[] issuers)
    {
        if (issuers.Length == 0 || issuers.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Name at least one configured issuer.", nameof(issuers));
        return new IssuerRequiredMetadata([.. issuers]);
    }
}
