using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Infrastructure.Identity;

// What JwtIdentityMiddleware makes of a validated principal's roles: each issuer's roles are read from its own RoleClaims, and a role in
// StaffRoles.All is kept only from an issuer set to grant staff roles (the default issuer unless set otherwise).
public class IssuerRoleMappingTests
{
    private const string MembersRolesClaim = "https://members.example.test/roles";

    private static readonly IdentityIssuers Issuers = new(
        Options.Create(new IdentityIssuersOptions
        {
            DefaultIssuer = "staff",
            Issuers = new(StringComparer.Ordinal)
            {
                ["staff"] = new IdentityIssuerOptions { Authority = "https://staff.example.test/", Audience = "api" },
                ["customers"] = new IdentityIssuerOptions { Authority = "https://customers.example.test/", Audience = "api", TenantClaim = "org_id" },
                ["members"] = new IdentityIssuerOptions { Authority = "https://members.example.test/", Audience = "api", TenantClaim = "org_id", RoleClaims = [MembersRolesClaim] },
                ["partners"] = new IdentityIssuerOptions { Authority = "https://partners.example.test/", Audience = "api", TenantId = "partner-tenant", GrantsStaffRoles = true },
            },
        }),
        Options.Create(new JwtIdentityOptions()),
        Options.Create(new BrowserSessionOptions()));

    [Fact]
    public async Task TheDefaultIssuersStaffRole_IsKept_WithItsOtherRoles()
    {
        Assert.NotEmpty(StaffRoles.All);
        foreach (var staffRole in StaffRoles.All)
        {
            var user = await RunAsync("Bearer", ("sub", "x"), ("tid", "t"), ("roles", staffRole), ("roles", "reviewer"));

            Assert.True(user.HasRole(staffRole));
            Assert.True(user.HasRole("reviewer"));
            Assert.Equal(new[] { staffRole, "reviewer" }.Order(StringComparer.Ordinal), user.Roles.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task AStaffRole_FromAnIssuerNotSetToGrantIt_IsDropped_AndThatIssuersOwnRolesPass()
    {
        foreach (var staffRole in StaffRoles.All)
        {
            var repeated = await RunAsync("Bearer.customers", ("sub", "x"), ("org_id", "t"), ("roles", staffRole), ("roles", "customer"));
            Assert.False(repeated.HasRole(staffRole));
            Assert.True(repeated.HasRole("customer"));
            Assert.Equal(["customer"], repeated.Roles);

            var asAnArray = await RunAsync("Bearer.customers", ("sub", "x"), ("org_id", "t"), ("roles", $"[\"{staffRole}\",\"customer\"]"));
            Assert.False(asAnArray.HasRole(staffRole));
            Assert.Equal(["customer"], asAnArray.Roles);
        }
    }

    [Fact]
    public async Task AnotherIssuerSetToGrantStaffRoles_KeepsThem()
    {
        foreach (var staffRole in StaffRoles.All)
        {
            var partner = await RunAsync("Bearer.partners", ("sub", "x"), ("roles", staffRole), ("roles", "partner"));

            Assert.True(partner.HasRole(staffRole));
            Assert.True(partner.HasRole("partner"));
        }
    }

    [Fact]
    public async Task AnIssuersRoleClaims_NameWhereItsRolesAre_AndNoOtherClaimIsRead()
    {
        var member = await RunAsync("Bearer.members", ("sub", "x"), ("org_id", "t"), (MembersRolesClaim, "customer"), (MembersRolesClaim, "staff"), ("roles", "auditor"));

        Assert.True(member.HasRole("customer"));
        Assert.False(member.HasRole("staff"));
        Assert.False(member.HasRole("auditor"));
        Assert.Equal(["customer"], member.Roles);

        var staff = await RunAsync("Bearer", ("sub", "x"), ("tid", "t"), (MembersRolesClaim, "auditor"));
        Assert.Empty(staff.Roles);
    }

    [Fact]
    public void StaffRoles_AreGrantedByTheDefaultIssuerOnly_UnlessSet_AndRolesAreInTheRolesClaimUnlessSet()
    {
        var defaultIssuer = new IdentityIssuer("staff", isDefault: true, new IdentityIssuerOptions());
        var otherIssuer = new IdentityIssuer("customers", isDefault: false, new IdentityIssuerOptions());

        Assert.True(defaultIssuer.GrantsStaffRoles);
        Assert.False(otherIssuer.GrantsStaffRoles);
        Assert.False(new IdentityIssuer("staff", isDefault: true, new IdentityIssuerOptions { GrantsStaffRoles = false }).GrantsStaffRoles);
        Assert.True(new IdentityIssuer("customers", isDefault: false, new IdentityIssuerOptions { GrantsStaffRoles = true }).GrantsStaffRoles);
        Assert.Equal(["roles"], defaultIssuer.RoleClaims);
        Assert.Equal(["roles"], otherIssuer.RoleClaims);
        Assert.Equal(["roles"], new IdentityIssuer("customers", isDefault: false, new IdentityIssuerOptions { RoleClaims = [] }).RoleClaims);
    }

    private static async Task<ICurrentUser> RunAsync(string scheme, params (string Type, string Value)[] claims)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims.Select(claim => new Claim(claim.Type, claim.Value)), authenticationType: scheme));
        var context = new DefaultHttpContext
        {
            User = principal,
            RequestServices = new ServiceCollection().AddSingleton(Issuers).BuildServiceProvider(),
        };
        context.Features.Set<IAuthenticateResultFeature>(new ResultFeature(AuthenticateResult.Success(new AuthenticationTicket(principal, scheme))));
        var accessor = new CurrentUserAccessor();

        await new JwtIdentityMiddleware(_ => Task.CompletedTask).InvokeAsync(context, accessor);

        Assert.True(accessor.IsAuthenticated);
        return accessor;
    }

    private sealed class ResultFeature(AuthenticateResult result) : IAuthenticateResultFeature
    {
        public AuthenticateResult? AuthenticateResult { get; set; } = result;
    }
}
