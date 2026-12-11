namespace StarterApp.Application.Infrastructure.Identity;

// A route that requires an issuer this deployment does not configure would refuse everyone; refuse to start instead.
// Runs once the pipeline is built, when every route is known.
internal sealed class IssuerRequirementCheck : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        next(app);
        Check(app.ApplicationServices);
    };

    private static void Check(IServiceProvider services)
    {
        if (services.GetService<EndpointDataSource>() is not { } endpoints)
            return;

        var issuers = services.GetRequiredService<IdentityIssuers>();
        var unknown = endpoints.Endpoints
            .SelectMany(endpoint => endpoint.Metadata.GetOrderedMetadata<IssuerRequiredMetadata>()
                .SelectMany(requirement => requirement.Issuers)
                .Where(name => issuers.Find(name) is null)
                .Select(name => $"{endpoint.DisplayName} requires issuer '{name}'"))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (unknown.Count > 0)
            throw new InvalidOperationException(
                $"Routes require issuers that are not under {IdentityIssuersOptions.IssuersSection}: {string.Join("; ", unknown)}.");
    }
}
