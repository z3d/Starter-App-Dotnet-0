using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.TestHost;

namespace StarterApp.Tests.Integration;

// Every /api/v1 route, through the real host. The convention tests check the metadata; this checks what a caller gets.
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class RouteRefusalTests : IAsyncLifetime
{
    private readonly ApiTestFixture _fixture;

    public RouteRefusalTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task EveryApiRoute_RefusesNoTokenAndAWrongScope_AndAdmitsTheRightOne()
    {
        using var client = _fixture.CreateUnauthenticatedClient();
        var routes = _fixture.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api/v1", StringComparison.Ordinal) == true)
            .Where(endpoint => endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is null)
            .ToList();
        Assert.NotEmpty(routes);

        foreach (var endpoint in routes)
        {
            var path = Fill(endpoint.RoutePattern);
            var scope = endpoint.Metadata.GetMetadata<ScopeRequiredMetadata>()?.Scope;
            var mfa = endpoint.Metadata.GetMetadata<TwoFactorRequiredMetadata>() is not null;
            foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                await RouteRefusals.AssertAsync(client, new HttpMethod(method), path, scope, mfa);
        }
    }

    // A derived project's routes that are for one issuer's users; the sample has none, so IssuerRouteHost stands in for them.
    [Fact]
    public async Task EveryRouteThatRequiresAnIssuer_RefusesAnotherIssuersValidToken_With403_AndAdmitsItsOwn()
    {
        await using var host = await IssuerRouteHost.StartAsync();
        using var client = host.GetTestClient();
        var routes = host.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetOrderedMetadata<IssuerRequiredMetadata>().Count > 0)
            .ToList();
        Assert.Equal(5, routes.Count);

        foreach (var endpoint in routes)
        {
            var path = Fill(endpoint.RoutePattern);
            var scope = endpoint.Metadata.GetMetadata<ScopeRequiredMetadata>()?.Scope;
            var mfa = endpoint.Metadata.GetMetadata<TwoFactorRequiredMetadata>() is not null;
            foreach (var tokens in IssuerTokensFor(endpoint.Metadata.GetOrderedMetadata<IssuerRequiredMetadata>()))
                foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                    await RouteRefusals.AssertAsync(client, new HttpMethod(method), path, scope, mfa, tokens);
        }
    }

    // Each accepted issuer is tried as the admitted one; the refused token is from an issuer the route does not accept, or none when it accepts both.
    private static IEnumerable<RouteRefusals.IssuerTokens> IssuerTokensFor(IReadOnlyList<IssuerRequiredMetadata> requirements)
    {
        var accepts = (string issuer) => requirements.All(requirement => requirement.Issuers.Contains(issuer));
        string Staff(string scopes, string methods) => TestJwtIdentity.CreateToken(scopes: scopes, authenticationMethods: methods);
        string Customer(string scopes, string methods) =>
            TwoIssuerTestIdentity.CustomerToken(scopes: scopes, acr: methods.Split(' ').Contains("mfa") ? TwoIssuerTestIdentity.CustomersMfaAcr : null);

        if (accepts(TwoIssuerTestIdentity.Staff) && accepts(TwoIssuerTestIdentity.Customers))
            return [new RouteRefusals.IssuerTokens(Staff, null), new RouteRefusals.IssuerTokens(Customer, null)];
        return accepts(TwoIssuerTestIdentity.Staff)
            ? [new RouteRefusals.IssuerTokens(Staff, TwoIssuerTestIdentity.CustomerToken())]
            : [new RouteRefusals.IssuerTokens(Customer, TestJwtIdentity.CreateToken())];
    }

    private static string Fill(RoutePattern pattern) =>
        "/" + string.Join('/', pattern.PathSegments.Select(segment => string.Concat(segment.Parts.Select(part => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternParameterPart parameter when parameter.ParameterPolicies.Any(policy => policy.Content == "guid") => Guid.CreateVersion7().ToString(),
            RoutePatternParameterPart parameter when parameter.ParameterPolicies.Any(policy => policy.Content is "int" or "long") => "1",
            RoutePatternParameterPart => "Pending",
            _ => string.Empty
        }))));
}
