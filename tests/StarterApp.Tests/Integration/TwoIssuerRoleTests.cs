using StarterApp.Application.Infrastructure.Identity.Session;
using static StarterApp.Tests.Integration.TwoIssuerTestIdentity;

namespace StarterApp.Tests.Integration;

// The roles GET /api/auth/session reports for each issuer's bearer token, through the real host with two issuers: a staff role counts only
// from an issuer set to grant it, and each issuer's roles are read from its own RoleClaims.
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class TwoIssuerRoleTests : IAsyncLifetime
{
    private const string CustomersRolesClaim = "https://customers-idp.example.test/roles";

    private readonly ApiTestFixture _fixture;

    public TwoIssuerRoleTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task TheDefaultIssuersToken_NamingStaff_GivesASessionWithTheStaffRole()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        var session = await SessionAsync(client, StaffTokenWithRoles("staff", "reviewer"));

        Assert.Equal(Staff, session.Issuer);
        Assert.Equal(["reviewer", "staff"], session.Roles);
    }

    [Fact]
    public async Task AnotherIssuersToken_NamingStaff_GivesASessionWithItsOwnRoles_ButNotStaff()
    {
        await using var host = Host(_fixture);
        using var client = Client(host);

        var session = await SessionAsync(client, CustomerToken(extraClaims: Roles("roles", "staff", "customer")));

        Assert.Equal(Customers, session.Issuer);
        Assert.Equal(["customer"], session.Roles);
    }

    [Fact]
    public async Task AnotherIssuerSetToGrantStaffRoles_KeepsTheStaffRole()
    {
        await using var host = Host(_fixture, new Dictionary<string, string?> { ["Identity:Issuers:customers:GrantsStaffRoles"] = "true" });
        using var client = Client(host);

        var session = await SessionAsync(client, CustomerToken(extraClaims: Roles("roles", "staff", "customer")));

        Assert.Equal(["customer", "staff"], session.Roles);
    }

    [Fact]
    public async Task AnIssuersRoleClaims_NameWhereItsRolesAre_AndTheRolesClaimIsThenNotRead()
    {
        await using var host = Host(_fixture, new Dictionary<string, string?> { ["Identity:Issuers:customers:RoleClaims:0"] = CustomersRolesClaim });
        using var client = Client(host);

        var claims = new Dictionary<string, object>
        {
            [CustomersRolesClaim] = new[] { "customer", "staff" },
            ["roles"] = new[] { "auditor" },
        };
        var session = await SessionAsync(client, CustomerToken(extraClaims: claims));

        Assert.Equal(["customer"], session.Roles);
    }

    private static async Task<BrowserSessionResponse> SessionAsync(HttpClient client, string token)
    {
        using var response = await client.SendAsync(Request(HttpMethod.Get, BrowserSessionEndpoints.SessionPath, token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BrowserSessionResponse>())!;
    }

    private static Dictionary<string, object> Roles(string claim, params string[] roles) => new() { [claim] = roles };
}
