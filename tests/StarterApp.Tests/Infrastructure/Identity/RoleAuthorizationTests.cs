using System.Net.Http.Headers;
using Microsoft.AspNetCore.TestHost;

namespace StarterApp.Tests.Infrastructure.Identity;

// RequireRole through real HTTP requests and the real identity pipeline with two issuers: the default issuer ("staff") grants staff roles,
// the other ("customers") does not, so a "staff" role in its token is gone before the route's filter looks.
public class RoleAuthorizationTests
{
    private const string StaffRoute = "/api/v1/role-staff";
    private const string CustomerRoute = "/api/v1/role-customer";
    private const string EitherRoute = "/api/v1/role-staff-or-customer";
    private const string BothRoute = "/api/v1/role-staff-and-customer";
    private const string RolesRoute = "/api/v1/role-list";

    [Fact]
    public async Task AStaffRoute_AdmitsTheDefaultIssuersStaff_AndRefusesAnotherIssuersTokenNamingStaff_With403()
    {
        await using var host = await StartAsync();
        using var client = host.GetTestClient();

        using var staff = await client.SendAsync(Get(StaffRoute, StaffToken("staff", "reviewer")));
        Assert.Equal(HttpStatusCode.OK, staff.StatusCode);

        using var customer = await client.SendAsync(Get(StaffRoute, CustomerToken("staff", "customer")));
        Assert.Equal(HttpStatusCode.Forbidden, customer.StatusCode);
        Assert.Contains("insufficient_scope", customer.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        Assert.Contains("staff", await customer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherIssuersOwnRole_IsAdmitted_WhereTheRouteNamesIt()
    {
        await using var host = await StartAsync();
        using var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get(CustomerRoute, CustomerToken("staff", "customer")))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get(EitherRoute, CustomerToken("staff", "customer")))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get(EitherRoute, StaffToken("staff")))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Get(BothRoute, CustomerToken("staff", "customer")))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Get(BothRoute, StaffToken("staff", "customer")))).StatusCode);
    }

    [Fact]
    public async Task ATokenWithoutTheRole_IsRefused_With403_AndNoTokenAtAll_With401()
    {
        await using var host = await StartAsync();
        using var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Get(StaffRoute, StaffToken("reviewer")))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Get(StaffRoute, TestJwtIdentity.CreateToken()))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(StaffRoute)).StatusCode);
    }

    [Fact]
    public async Task TheCurrentUsersRoles_AreTheTokensRoles_LessAStaffRoleFromAnIssuerThatDoesNotGrantIt()
    {
        await using var host = await StartAsync();
        using var client = host.GetTestClient();

        Assert.Equal(["reviewer", "staff"], await RolesAsync(client, StaffToken("staff", "reviewer")));
        Assert.Equal(["customer"], await RolesAsync(client, CustomerToken("staff", "customer")));
    }

    private static Task<WebApplication> StartAsync() =>
        IssuerRouteHost.StartAsync(app =>
        {
            app.MapGet(StaffRoute, () => Results.Ok()).RequireAuthorization().RequireRole("staff");
            app.MapGet(CustomerRoute, () => Results.Ok()).RequireAuthorization().RequireRole("customer");
            app.MapGet(EitherRoute, () => Results.Ok()).RequireAuthorization().RequireRole("staff", "customer");
            app.MapGet(BothRoute, () => Results.Ok()).RequireAuthorization().RequireRole("staff").RequireRole("customer");
            app.MapGet(RolesRoute, (ICurrentUser user) => Results.Ok(user.Roles.Order(StringComparer.Ordinal).ToList())).RequireAuthorization();
        });

    private static async Task<List<string>> RolesAsync(HttpClient client, string token)
    {
        using var response = await client.SendAsync(Get(RolesRoute, token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<string>>())!;
    }

    private static string StaffToken(params string[] roles) => TwoIssuerTestIdentity.StaffTokenWithRoles(roles);

    private static string CustomerToken(params string[] roles) =>
        TwoIssuerTestIdentity.CustomerToken(extraClaims: new Dictionary<string, object> { ["roles"] = roles });

    private static HttpRequestMessage Get(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }
}
