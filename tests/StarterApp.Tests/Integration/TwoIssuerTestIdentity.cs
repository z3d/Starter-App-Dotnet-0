using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace StarterApp.Tests.Integration;

// A second self-issued signer beside TestJwtIdentity's. "staff" is the default issuer and reuses TestJwtIdentity's issuer, audience and key;
// "customers" has its own, and claims of its own shape: scopes in scp, the second factor as an acr value, the tenant in org_id.
internal static class TwoIssuerTestIdentity
{
    public const string Staff = "staff";
    public const string Customers = "customers";
    public const string CustomersScheme = "Bearer.customers";
    public const string CustomersIssuer = "https://customers-idp.example.test/";
    public const string CustomersAudience = "starterapp-api-customers";
    public const string CustomersTenantClaim = "org_id";
    public const string CustomersMfaAcr = "urn:customers-tests:mfa";
    public const string CustomersStepUpAcrValues = "urn:customers-tests:loa:mfa";

    public static RsaSecurityKey CustomersSigningKey { get; } = new(RSA.Create(2048)) { KeyId = "customers-key-1" };

    public static IReadOnlyDictionary<string, string?> Configuration { get; } = new Dictionary<string, string?>
    {
        ["Identity:DefaultIssuer"] = Staff,
        ["Identity:Issuers:staff:DisplayName"] = "Staff",
        ["Identity:Issuers:staff:Issuer"] = TestJwtIdentity.Issuer,
        ["Identity:Issuers:staff:Audience"] = TestJwtIdentity.Audience,
        ["Identity:Issuers:staff:ClockSkewSeconds"] = "0",
        ["Identity:Issuers:staff:StepUpAcrValues"] = TestJwtIdentity.StepUpAcrValues,
        ["Identity:Issuers:customers:DisplayName"] = "Customers",
        ["Identity:Issuers:customers:Issuer"] = CustomersIssuer,
        ["Identity:Issuers:customers:Audience"] = CustomersAudience,
        ["Identity:Issuers:customers:ClockSkewSeconds"] = "0",
        ["Identity:Issuers:customers:StepUpAcrValues"] = CustomersStepUpAcrValues,
        ["Identity:Issuers:customers:TenantClaim"] = CustomersTenantClaim,
        ["Identity:Issuers:customers:ScopeClaims:0"] = "scp",
        ["Identity:Issuers:customers:AuthenticationMethodClaims:0"] = "acr",
        ["Identity:Issuers:customers:MfaValues:0"] = CustomersMfaAcr,
    };

    // The fixture's and appsettings.json's flat Identity settings would be the other shape at once, which start-up refuses.
    public static IReadOnlyDictionary<string, string?> NoFlatIssuer { get; } = new Dictionary<string, string?>
    {
        ["Identity:Audience"] = "",
        ["Identity:ClockSkewSeconds"] = "30",
        ["Identity:StepUpAcrValues"] = "",
    };

    public static WebApplicationFactory<IApiMarker> Host(
        ApiTestFixture fixture,
        IReadOnlyDictionary<string, string?>? extraSettings = null,
        Action<IServiceCollection>? extraServices = null) =>
        fixture.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(NoFlatIssuer);
                configuration.AddInMemoryCollection(Configuration);
                if (extraSettings is not null)
                    configuration.AddInMemoryCollection(extraSettings);
            });
            builder.ConfigureTestServices(services =>
            {
                ConfigureCustomersValidation(services);
                extraServices?.Invoke(services);
            });
        });

    public static void ConfigureCustomersValidation(IServiceCollection services) =>
        services.PostConfigure<JwtBearerOptions>(CustomersScheme, options =>
        {
            options.Authority = null;
            options.ConfigurationManager = null;
            options.TokenValidationParameters.ValidIssuer = CustomersIssuer;
            options.TokenValidationParameters.IssuerSigningKey = CustomersSigningKey;
        });

    public static HttpClient Client(WebApplicationFactory<IApiMarker> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public static string StaffToken(string subject = TestJwtIdentity.DefaultSubject, string? tenantId = TestJwtIdentity.DefaultTenantId) =>
        TestJwtIdentity.CreateToken(subject: subject, tenantId: tenantId);

    // The default issuer's token as TestJwtIdentity makes it, with its roles in the roles claim.
    public static string StaffTokenWithRoles(params string[] roles)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = TestJwtIdentity.Issuer,
            Audience = TestJwtIdentity.Audience,
            NotBefore = now.AddMinutes(-1),
            IssuedAt = now.AddMinutes(-1),
            Expires = now.AddMinutes(5),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = TestJwtIdentity.DefaultSubject,
                ["tid"] = TestJwtIdentity.DefaultTenantId,
                ["scope"] = TestJwtIdentity.DefaultScopes,
                ["amr"] = TestJwtIdentity.DefaultAuthenticationMethods.Split(' '),
                ["roles"] = roles,
            },
            SigningCredentials = new SigningCredentials(TestJwtIdentity.SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }

    public static string CustomerToken(
        string subject = TestJwtIdentity.DefaultSubject,
        string? tenantId = TestJwtIdentity.DefaultTenantId,
        string? scopes = TestJwtIdentity.DefaultScopes,
        string? acr = CustomersMfaAcr,
        string issuer = CustomersIssuer,
        string audience = CustomersAudience,
        SecurityKey? signingKey = null,
        IReadOnlyDictionary<string, object>? extraClaims = null)
    {
        var claims = new Dictionary<string, object> { ["sub"] = subject };
        if (tenantId is not null)
            claims[CustomersTenantClaim] = tenantId;
        if (scopes is not null)
            claims["scp"] = scopes;
        if (acr is not null)
            claims["acr"] = acr;
        foreach (var (type, value) in extraClaims ?? new Dictionary<string, object>())
            claims[type] = value;

        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = now.AddMinutes(-1),
            IssuedAt = now.AddMinutes(-1),
            Expires = now.AddMinutes(5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(signingKey ?? CustomersSigningKey, SecurityAlgorithms.RsaSha256),
        });
    }

    public static HttpRequestMessage Request(HttpMethod method, string path, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return request;
    }
}
