namespace StarterApp.Application.Infrastructure.Identity;

internal sealed class IssuerEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var requirements = context.HttpContext.GetEndpoint()
            ?.Metadata
            .GetOrderedMetadata<IssuerRequiredMetadata>() ?? [];

        if (requirements.Count == 0)
            return await next(context);

        var currentUser = context.HttpContext.RequestServices.GetService<ICurrentUser>();
        if (currentUser is not { IsAuthenticated: true })
            return BearerChallenges.Unauthenticated(context);

        var unmet = requirements.FirstOrDefault(requirement => !requirement.Issuers.Contains(currentUser.Issuer, StringComparer.Ordinal));
        return unmet is null
            ? await next(context)
            : Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Forbidden",
                detail: $"This operation accepts tokens only from {string.Join(" or ", unmet.Issuers)}.");
    }
}
