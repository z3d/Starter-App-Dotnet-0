using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Infrastructure.Identity;

// What JwtIdentityMiddleware makes of a validated principal when several issuers are configured: the issuer is the scheme that validated
// the token, each issuer's claims are read by its own mapping, and the default issuer's subjects are the only ones stored as they are.
public class IssuerIdentityMappingTests
{
    private static readonly IdentityIssuers Issuers = new(
        Options.Create(new IdentityIssuersOptions
        {
            DefaultIssuer = "staff",
            Issuers = new(StringComparer.Ordinal)
            {
                ["staff"] = new IdentityIssuerOptions { Authority = "https://staff.example.test/", Audience = "api" },
                ["customers"] = new IdentityIssuerOptions
                {
                    Authority = "https://customers.example.test/",
                    Audience = "api",
                    TenantClaim = "org_id",
                    ScopeClaims = ["permissions"],
                    AuthenticationMethodClaims = ["acr"],
                    MfaValues = ["http://schemas.openid.net/pape/policies/2007/06/multi-factor"],
                },
                ["partners"] = new IdentityIssuerOptions { Authority = "https://partners.example.test/", Audience = "api", TenantId = "partner-tenant", GrantsElevatedScopes = true },
            },
        }),
        Options.Create(new JwtIdentityOptions()),
        Options.Create(new BrowserSessionOptions()));

    [Fact]
    public async Task TheIssuer_IsTheSchemeThatValidatedTheToken_NeverAClaim()
    {
        var user = await RunAsync("Bearer.customers", ("sub", "x"), ("org_id", "t"), ("iss", "https://staff.example.test/"), ("issuer", "staff"));

        Assert.Equal("customers", user.Issuer);
        Assert.Equal("customers#x", user.Subject);
    }

    [Fact]
    public async Task TheDefaultIssuersSubject_IsStoredAsItIs()
    {
        var user = await RunAsync("Bearer", ("sub", "x"), ("tid", "t"));

        Assert.Equal("staff", user.Issuer);
        Assert.Equal("x", user.Subject);
    }

    [Fact]
    public async Task ADefaultIssuerSubject_ShapedLikeAnotherIssuers_HasNoIdentity()
    {
        var user = await RunAsync("Bearer", ("sub", "customers#x"), ("tid", "t"));

        Assert.False(user.IsAuthenticated);
    }

    [Fact]
    public async Task ASchemeThatIsNoIssuers_HasNoIdentity()
    {
        var user = await RunAsync("Cookies", ("sub", "x"), ("tid", "t"));

        Assert.False(user.IsAuthenticated);
    }

    [Fact]
    public async Task EachIssuer_ReadsItsTenantFromItsOwnClaim_OrItsFixedTenant()
    {
        Assert.Equal("org-1", (await RunAsync("Bearer.customers", ("sub", "x"), ("org_id", "org-1"), ("tid", "other"))).TenantId);
        Assert.False((await RunAsync("Bearer.customers", ("sub", "x"), ("tid", "other"))).IsAuthenticated);
        Assert.Equal("partner-tenant", (await RunAsync("Bearer.partners", ("sub", "x"), ("tid", "claimed"))).TenantId);
    }

    [Fact]
    public async Task EachIssuer_ReadsScopesAndTheSecondFactorFromItsOwnClaims()
    {
        var customer = await RunAsync("Bearer.customers", ("sub", "x"), ("org_id", "t"), ("permissions", "orders:read"), ("scope", "orders:write"),
            ("acr", "http://schemas.openid.net/pape/policies/2007/06/multi-factor"), ("amr", "pwd"));
        Assert.True(customer.HasScope("orders:read"));
        Assert.False(customer.HasScope("orders:write"));
        Assert.True(customer.HasAuthenticationMethod("mfa"));
        Assert.False(customer.HasAuthenticationMethod("pwd"));

        var customerWithAmrOnly = await RunAsync("Bearer.customers", ("sub", "x"), ("org_id", "t"), ("amr", "mfa"));
        Assert.False(customerWithAmrOnly.HasAuthenticationMethod("mfa"));

        var staff = await RunAsync("Bearer", ("sub", "x"), ("tid", "t"), ("scp", "orders:read"), ("acr", "http://schemas.openid.net/pape/policies/2007/06/multi-factor"));
        Assert.True(staff.HasScope("orders:read"));
        Assert.False(staff.HasAuthenticationMethod("mfa"));
    }

    [Fact]
    public async Task AnElevatedScope_IsKeptFromTheDefaultIssuer_AndDroppedFromAnyOtherIssuerThatIsNotSetToGrantIt()
    {
        Assert.NotEmpty(ElevatedScopes.All);
        foreach (var elevated in ElevatedScopes.All)
        {
            var staff = await RunAsync("Bearer", ("sub", "x"), ("tid", "t"), ("scp", $"orders:read {elevated}"));
            Assert.True(staff.HasScope(elevated));

            var customer = await RunAsync("Bearer.customers", ("sub", "x"), ("org_id", "t"), ("permissions", $"orders:read {elevated}"));
            Assert.False(customer.HasScope(elevated));
            Assert.True(customer.HasScope("orders:read"));

            var customerWithAnArray = await RunAsync("Bearer.customers", ("sub", "x"), ("org_id", "t"), ("permissions", $"[\"{elevated}\",\"orders:read\"]"));
            Assert.False(customerWithAnArray.HasScope(elevated));
            Assert.True(customerWithAnArray.HasScope("orders:read"));

            var partner = await RunAsync("Bearer.partners", ("sub", "x"), ("scope", elevated));
            Assert.True(partner.HasScope(elevated));
        }
    }

    [Fact]
    public void TheDefaultIssuer_CanBeSetNotToGrantElevatedScopes()
    {
        var issuer = new IdentityIssuer("staff", isDefault: true, new IdentityIssuerOptions { GrantsElevatedScopes = false });

        Assert.False(issuer.GrantsElevatedScopes);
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

        return accessor;
    }

    private sealed class ResultFeature(AuthenticateResult result) : IAuthenticateResultFeature
    {
        public AuthenticateResult? AuthenticateResult { get; set; } = result;
    }
}
