namespace StarterApp.Tests.Conventions;

// The API authenticates one way: a self-contained JWT, validated by the bearer scheme of the issuer that signed it, chosen by the one
// forwarding scheme. Nothing else registers a scheme, so no cookie, OpenID Connect or introspection handler can sit beside them.
public class IdentitySchemeConventionTests : ConventionTestBase
{
    private static readonly (string Type, string Member)[] SchemeRegistrations =
    [
        ("AuthenticationServiceCollectionExtensions", "AddAuthentication"),
        ("AuthenticationBuilder", "AddScheme"),
        ("AuthenticationBuilder", "AddPolicyScheme"),
        ("AuthenticationBuilder", "AddRemoteScheme"),
        ("AuthenticationOptions", "AddScheme"),
        ("JwtBearerExtensions", "AddJwtBearer"),
        ("CookieExtensions", "AddCookie"),
        ("OpenIdConnectExtensions", "AddOpenIdConnect"),
    ];

    [Fact]
    public void OnlyIdentityIssuerRegistration_RegistersAnAuthenticationScheme()
    {
        var failures = ApplicationTypes()
            .Where(type => type.IsClass && !IsWithin(type, typeof(IdentityIssuerRegistration)))
            .SelectMany(type => GetAllMethodsIncludingStateMachines(type)
                .SelectMany(method => SchemeRegistrations
                    .Where(registration => IlReferencesMember(method, registration.Type, registration.Member))
                    .Select(registration => $"{type.FullName}.{method.Name} calls {registration.Type}.{registration.Member}.")))
            .Distinct()
            .ToList();

        Assert.True(failures.Count == 0,
            "Authentication schemes are registered only by IdentityIssuerRegistration, one bearer scheme per configured issuer:\n" + string.Join("\n", failures));
    }

    public static TheoryData<string, Dictionary<string, string?>> Shapes => new()
    {
        { "one issuer, flat settings", new() { ["Identity:Authority"] = "https://idp.example.test/realms/a", ["Identity:Audience"] = "api" } },
        {
            "two issuers", new()
            {
                ["Identity:DefaultIssuer"] = "staff",
                ["Identity:Issuers:staff:Authority"] = "https://staff.example.test/",
                ["Identity:Issuers:staff:Audience"] = "api",
                ["Identity:Issuers:customers:Authority"] = "https://customers.example.test/",
                ["Identity:Issuers:customers:Audience"] = "api",
            }
        },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public async Task EveryScheme_IsABearerSchemeForAConfiguredIssuer_OrTheOneForwardingScheme(string shape, Dictionary<string, string?> settings)
    {
        using var provider = BuildProvider(settings);
        var schemes = provider.GetRequiredService<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>();
        var issuers = provider.GetRequiredService<IdentityIssuers>();

        var failures = (await schemes.GetAllSchemesAsync())
            .Where(scheme => !(scheme.HandlerType == typeof(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerHandler) && issuers.ForScheme(scheme.Name) is not null)
                && !(scheme.HandlerType == typeof(Microsoft.AspNetCore.Authentication.PolicySchemeHandler) && scheme.Name == IdentityIssuers.ForwardingScheme))
            .Select(scheme => $"{scheme.Name} ({scheme.HandlerType.Name})")
            .ToList();

        Assert.True(failures.Count == 0, $"{shape}: schemes that are neither an issuer's bearer scheme nor the forwarding scheme: {string.Join(", ", failures)}");
        Assert.Equal(issuers.All.Count + 1, (await schemes.GetAllSchemesAsync()).Count());
        Assert.Equal(IdentityIssuers.ForwardingScheme, (await schemes.GetDefaultAuthenticateSchemeAsync())!.Name);
        Assert.Equal(IdentityIssuers.ForwardingScheme, (await schemes.GetDefaultChallengeSchemeAsync())!.Name);
        Assert.Equal(IdentityIssuers.ForwardingScheme, (await schemes.GetDefaultForbidSchemeAsync())!.Name);
    }

    private static bool IsWithin(Type type, Type owner)
    {
        for (var current = type; current is not null; current = current.DeclaringType)
            if (current == owner)
                return true;
        return false;
    }

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var environment = new Moq.Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddJwtIdentity(configuration, environment.Object);
        return services.BuildServiceProvider();
    }
}
