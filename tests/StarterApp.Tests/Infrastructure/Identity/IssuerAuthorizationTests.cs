using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.TestHost;
using Microsoft.OpenApi;

namespace StarterApp.Tests.Infrastructure.Identity;

public class IssuerAuthorizationTests
{
    [Fact]
    public async Task ARouteForOneIssuer_RefusesAnotherIssuersValidToken_With403_WithoutAStepUpChallenge()
    {
        await using var host = await IssuerRouteHost.StartAsync();
        using var client = host.GetTestClient();

        using var response = await client.SendAsync(Get(IssuerRouteHost.StaffOnly, TwoIssuerTestIdentity.CustomerToken()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("WWW-Authenticate"));
        Assert.Contains("only from staff", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get(IssuerRouteHost.StaffOnly, TestJwtIdentity.CreateToken()))).StatusCode);
    }

    [Fact]
    public async Task TheStepUpChallenge_NamesTheAcrValuesOfTheIssuerThatValidatedTheToken()
    {
        await using var host = await IssuerRouteHost.StartAsync();
        using var client = host.GetTestClient();

        using var customer = await client.SendAsync(Post(IssuerRouteHost.CustomersOnly, TwoIssuerTestIdentity.CustomerToken(acr: null)));
        using var staff = await client.SendAsync(Post(IssuerRouteHost.StaffOnly, TestJwtIdentity.CreateToken(authenticationMethods: "pwd")));

        Assert.Equal(HttpStatusCode.Forbidden, customer.StatusCode);
        Assert.Contains($"acr_values=\"{TwoIssuerTestIdentity.CustomersStepUpAcrValues}\"", customer.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        Assert.Contains($"acr_values=\"{TestJwtIdentity.StepUpAcrValues}\"", staff.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARouteThatRequiresAnIssuerNobodyConfigured_StopsStartUp()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => IssuerRouteHost.StartAsync(app =>
            app.MapGet("/api/v1/partners-only", () => Results.Ok()).RequireAuthorization().RequireIssuer("partners")));

        Assert.Contains("requires issuer 'partners'", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheOpenApiDocument_ShowsEachIssuerAsItsOwnScheme_AndEachOperationTheIssuersItAccepts()
    {
        await using var host = await IssuerRouteHost.StartAsync();
        var document = await host.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1").GetOpenApiDocumentAsync();
        using var stream = new MemoryStream();
        await document.SerializeAsJsonAsync(stream, OpenApiSpecVersion.OpenApi3_1);
        var json = JsonNode.Parse(stream.ToArray())!;

        var schemes = json["components"]!["securitySchemes"]!.AsObject().Select(pair => pair.Key).Order(StringComparer.Ordinal);
        Assert.Equal(["Bearer", TwoIssuerTestIdentity.CustomersScheme], schemes);
        Assert.Equal(["Bearer"], Requirements(json, IssuerRouteHost.StaffOnly));
        Assert.Equal([TwoIssuerTestIdentity.CustomersScheme], Requirements(json, IssuerRouteHost.CustomersOnly));
        Assert.Equal(["Bearer", TwoIssuerTestIdentity.CustomersScheme], Requirements(json, IssuerRouteHost.Either).Order(StringComparer.Ordinal));
    }

    private static IEnumerable<string> Requirements(JsonNode document, string path) =>
        document["paths"]![path]!["get"]!["security"]!.AsArray().SelectMany(requirement => requirement!.AsObject().Select(pair => pair.Key));

    private static HttpRequestMessage Get(string path, string token) => WithToken(new HttpRequestMessage(HttpMethod.Get, path), token);

    private static HttpRequestMessage Post(string path, string token) =>
        WithToken(new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") }, token);

    private static HttpRequestMessage WithToken(HttpRequestMessage request, string token)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }
}
