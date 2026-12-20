namespace StarterApp.Application.Infrastructure.Identity;

internal sealed class RoleEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var required = context.HttpContext.GetEndpoint()
            ?.Metadata
            .GetOrderedMetadata<RoleRequiredMetadata>() ?? [];

        if (required.Count == 0)
            return await next(context);

        var currentUser = context.HttpContext.RequestServices.GetService<ICurrentUser>();
        if (currentUser is not { IsAuthenticated: true })
            return BearerChallenges.Unauthenticated(context);

        // Each RequireRole call lists the roles any one of which admits the caller; every call must be satisfied.
        var unmet = required.FirstOrDefault(metadata => !metadata.Roles.Any(currentUser.HasRole));
        if (unmet == null)
            return await next(context);

        return BearerChallenges.Forbidden(context, "Forbidden",
            $"This is for {string.Join(" or ", unmet.Roles.Select(RoleWords))}; the token names none of those roles.",
            BearerChallenges.InsufficientRole());
    }

    // A project names its roles in words here, so a refusal does not show a raw role name.
    internal static string RoleWords(string role) => role;
}
