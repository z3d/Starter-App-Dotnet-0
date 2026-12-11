using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace StarterApp.Application.Infrastructure.Identity;

// Without this security scheme, Scalar shows no place to enter a token and every Test Request gets a 401.
public static class JwtIdentityOpenApi
{
    public static void ApplySecuritySchemes(OpenApiDocument document) => ApplySecuritySchemes(document, null);

    // One security scheme per issuer, named by its authentication scheme; with one issuer that is "Bearer" alone, as it always was.
    public static void ApplySecuritySchemes(OpenApiDocument document, IdentityIssuers? issuers)
    {
        ArgumentNullException.ThrowIfNull(document);

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Security ??= [];

        var all = issuers?.All ?? [];
        if (all.Count <= 1)
        {
            AddScheme(document, IdentityIssuers.DefaultScheme, "OIDC access token; locally, mint one from the dev Keycloak realm (client starterapp-dev).");
            return;
        }

        foreach (var issuer in all)
            AddScheme(document, issuer.SchemeName, $"OIDC access token from {issuer.DisplayName} (issuer '{issuer.Name}').");
    }

    // A route that requires issuers lists only theirs; a caller may use any one of them.
    public static void ApplyIssuerRequirement(OpenApiOperation operation, OpenApiOperationTransformerContext context, IdentityIssuers? issuers)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        var required = context.Description.ActionDescriptor.EndpointMetadata.OfType<IssuerRequiredMetadata>().ToList();
        if (required.Count == 0 || issuers is null || context.Document is null)
            return;

        var allowed = issuers.All.Where(issuer => required.All(requirement => requirement.Issuers.Contains(issuer.Name, StringComparer.Ordinal))).ToList();
        operation.Security = [.. allowed.Select(issuer => new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(issuers.All.Count == 1 ? IdentityIssuers.DefaultScheme : issuer.SchemeName, context.Document)] = []
        })];
    }

    private static void AddScheme(OpenApiDocument document, string name, string description)
    {
        document.Components!.SecuritySchemes![name] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = description
        };
        document.Security!.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(name, document)] = []
        });
    }

    public static void ApplyAnonymousAccess(OpenApiOperation operation, OpenApiOperationTransformerContext context)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        if (context.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
            operation.Security = [];
    }
}
