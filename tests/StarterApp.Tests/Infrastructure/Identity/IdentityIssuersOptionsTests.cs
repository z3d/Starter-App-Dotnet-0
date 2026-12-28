using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Moq;

namespace StarterApp.Tests.Infrastructure.Identity;

public class IdentityIssuersOptionsTests
{
    private static Dictionary<string, string?> TwoIssuers() => new()
    {
        ["Identity:DefaultIssuer"] = "staff",
        ["Identity:Issuers:staff:Authority"] = "https://staff.example.test/realms/staff",
        ["Identity:Issuers:staff:Audience"] = "starterapp-api",
        ["Identity:Issuers:customers:Authority"] = "https://customers.example.test/",
        ["Identity:Issuers:customers:Audience"] = "https://api.example.test",
    };

    [Fact]
    public void FlatSettings_AreOneIssuerNamedDefault_OnTheBearerScheme()
    {
        using var provider = BuildProvider("Production", new Dictionary<string, string?>
        {
            ["Identity:Authority"] = "https://idp.example.com/realms/starterapp",
            ["Identity:Audience"] = "starterapp-api",
        });

        var issuers = provider.GetRequiredService<IdentityIssuers>();

        var only = Assert.Single(issuers.All);
        Assert.Equal(IdentityIssuers.DefaultName, only.Name);
        Assert.True(only.IsDefault);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, only.SchemeName);
        Assert.Equal("starterapp-api", only.Options.Audience);
        Assert.Equal(string.Empty, only.SubjectPrefix);
    }

    [Fact]
    public async Task NamedIssuers_EachGetTheirOwnBearerScheme_WithTheirOwnAuthorityAndAudience_AndNothingElseIsRegistered()
    {
        using var provider = BuildProvider("Production", TwoIssuers());

        var schemes = await provider.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.Equal(["Bearer", "Bearer.customers", IdentityIssuers.ForwardingScheme], schemes.Select(scheme => scheme.Name).Order(StringComparer.Ordinal));
        Assert.Equal(IdentityIssuers.ForwardingScheme, (await provider.GetRequiredService<IAuthenticationSchemeProvider>().GetDefaultAuthenticateSchemeAsync())!.Name);

        var bearer = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();
        Assert.Equal("https://staff.example.test/realms/staff", bearer.Get("Bearer").Authority);
        Assert.Equal("starterapp-api", bearer.Get("Bearer").TokenValidationParameters.ValidAudience);
        Assert.Equal("https://customers.example.test/", bearer.Get("Bearer.customers").Authority);
        Assert.Equal("https://api.example.test", bearer.Get("Bearer.customers").TokenValidationParameters.ValidAudience);
        Assert.False(bearer.Get("Bearer.customers").SaveToken);
        Assert.False(bearer.Get("Bearer.customers").MapInboundClaims);
        Assert.Equal(JwtIdentityOptions.AllowedSigningAlgorithms, bearer.Get("Bearer.customers").TokenValidationParameters.ValidAlgorithms);
        Assert.NotSame(bearer.Get("Bearer").ConfigurationManager, bearer.Get("Bearer.customers").ConfigurationManager);

        var issuers = provider.GetRequiredService<IdentityIssuers>();
        Assert.Equal("staff", issuers.Default.Name);
        Assert.Equal("customers#", issuers.Find("customers")!.SubjectPrefix);
        Assert.Equal("Bearer.customers", issuers.SchemeForTokenIssuer("https://customers.example.test/"));
        Assert.Equal("Bearer", issuers.SchemeForTokenIssuer("https://staff.example.test/realms/staff"));
        Assert.Equal("Bearer", issuers.SchemeForTokenIssuer("https://unknown.example.test/"));
    }

    [Theory]
    [InlineData("Identity:Authority", "https://idp.example.com/realms/starterapp")]
    [InlineData("Identity:Audience", "starterapp-api")]
    [InlineData("Identity:ClockSkewSeconds", "10")]
    [InlineData("Identity:Session:ClientId", "starterapp-session")]
    public void BothShapes_FailValidation_NamingTheFlatSetting(string flatSetting, string value)
    {
        var settings = TwoIssuers();
        settings[flatSetting] = value;

        var failure = Fails("Production", settings);

        Assert.Contains($"{flatSetting} is a single-issuer setting", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultIssuer_WithNoIssuerList_FailsValidation()
    {
        var failure = Fails("Testing", new Dictionary<string, string?> { ["Identity:Audience"] = "api", ["Identity:DefaultIssuer"] = "staff" });

        Assert.Contains("Identity:DefaultIssuer names an issuer", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoIssuers_WithTheSameAuthority_FailValidation()
    {
        var settings = TwoIssuers();
        settings["Identity:Issuers:customers:Authority"] = "https://STAFF.example.test/realms/staff/";

        var failure = Fails("Production", settings);

        Assert.Contains("Identity:Issuers:customers:Authority and Identity:Issuers:staff:Authority are the same authority", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoIssuerNames_DifferingOnlyByCase_InTwoSources_FailValidation()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(TwoIssuers())
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:Issuers:Staff:Audience"] = "another-api" })
            .Build();

        var failure = Fails("Production", configuration);

        Assert.Contains("Identity:Issuers:Staff: an issuer name is lower-case", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void AnIssuerName_EndingInALineBreak_FailsValidation()
    {
        var settings = TwoIssuers();
        settings["Identity:Issuers:other\n:Authority"] = "https://other.example.test/realms/other";
        settings["Identity:Issuers:other\n:Audience"] = "other-api";

        Assert.Contains("an issuer name is lower-case", Fails("Production", settings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a settings file")]
    [InlineData("an environment variable")]
    [InlineData("the command line")]
    public void AHostWhoseIssuerNameEndsInALineBreak_DoesNotStart_WhicheverSourceNamesIt(string source)
    {
        using (var provider = BuildProvider("Production", From(source, "other")))
            provider.GetRequiredService<IStartupValidator>().Validate();

        using var broken = BuildProvider("Production", From(source, "other\n"));
        var failure = Assert.Throws<OptionsValidationException>(() => broken.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains("Identity:Issuers:other\n: an issuer name is lower-case", failure.Message, StringComparison.Ordinal);
    }

    private static IConfigurationRoot From(string source, string issuer)
    {
        var builder = new ConfigurationBuilder().AddInMemoryCollection(TwoIssuers());
        var settings = new Dictionary<string, string> { ["Authority"] = "https://other.example.test/realms/other", ["Audience"] = "other-api" };
        if (source == "a settings file")
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new { Identity = new { Issuers = new Dictionary<string, object> { [issuer] = settings } } });
            return builder.AddJsonStream(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))).Build();
        }

        if (source == "the command line")
            return builder.AddCommandLine([.. settings.Select(setting => $"--Identity:Issuers:{issuer}:{setting.Key}={setting.Value}")]).Build();

        var prefix = $"ISSUERS_{Guid.NewGuid():N}_";
        var names = settings.ToDictionary(setting => $"{prefix}Identity__Issuers__{issuer}__{setting.Key}", setting => setting.Value);
        try
        {
            foreach (var (name, value) in names)
                Environment.SetEnvironmentVariable(name, value);
            return builder.AddEnvironmentVariables(prefix).Build();
        }
        finally
        {
            foreach (var name in names.Keys)
                Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public void AnIssuer_WithNoAudience_FailsValidation_NamingIt()
    {
        var settings = TwoIssuers();
        settings.Remove("Identity:Issuers:customers:Audience");

        var failure = Fails("Production", settings);

        Assert.Contains("Identity:Issuers:customers:Audience is required", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void SeveralIssuers_WithNoDefaultIssuer_FailValidation()
    {
        var settings = TwoIssuers();
        settings.Remove("Identity:DefaultIssuer");

        Assert.Contains("Identity:DefaultIssuer is required", Fails("Production", settings), StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultIssuer_ThatIsNotListed_FailsValidation()
    {
        var settings = TwoIssuers();
        settings["Identity:DefaultIssuer"] = "partners";

        Assert.Contains("Identity:DefaultIssuer is 'partners'", Fails("Production", settings), StringComparison.Ordinal);
    }

    [Fact]
    public void OneNamedIssuer_IsTheDefault_WithoutSayingSo()
    {
        using var provider = BuildProvider("Production", new Dictionary<string, string?>
        {
            ["Identity:Issuers:staff:Authority"] = "https://staff.example.test/realms/staff",
            ["Identity:Issuers:staff:Audience"] = "starterapp-api",
        });

        var issuers = provider.GetRequiredService<IdentityIssuers>();

        Assert.Equal("staff", Assert.Single(issuers.All).Name);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, issuers.Default.SchemeName);
    }

    [Theory]
    [InlineData("Identity:Issuers:customers:Authority", null, "Identity:Issuers:customers:Authority is required outside Development")]
    [InlineData("Identity:Issuers:customers:Authority", "http://customers.example.test/", "Identity:Issuers:customers:Authority must be an absolute http(s) URI")]
    [InlineData("Identity:Issuers:customers:RequireHttpsMetadata", "false", "Identity:Issuers:customers:RequireHttpsMetadata=false is only allowed")]
    [InlineData("Identity:Issuers:customers:Audience", "REPLACE-ME", "Identity:Issuers:customers:Audience still holds a REPLACE-ME placeholder")]
    [InlineData("Identity:Issuers:customers:ClockSkewSeconds", "301", "Identity:Issuers:customers:ClockSkewSeconds must be between 0 and 300")]
    [InlineData("Identity:Issuers:customers:TenantId", "tenant-1", "Identity:Issuers:customers sets both TenantClaim and TenantId")]
    [InlineData("Identity:Issuers:customers:Session:ClientId", "customers-web", "Identity:Session:WebOrigin must be the web app's origin")]
    public void EachIssuer_IsHeldToTheSingleIssuerRules(string setting, string? value, string expected)
    {
        var settings = TwoIssuers();
        settings["Identity:Issuers:customers:TenantClaim"] = setting.EndsWith(":TenantId", StringComparison.Ordinal) ? "org_id" : null;
        settings[setting] = value;

        Assert.Contains(expected, Fails("Production", settings), StringComparison.Ordinal);
    }

    [Fact]
    public void ASecondIssuer_WithNeitherAuthorityNorIssuer_FailsValidation_EvenInTesting()
    {
        var settings = TwoIssuers();
        settings.Remove("Identity:Issuers:customers:Authority");

        Assert.Contains("Identity:Issuers:customers needs Authority or Issuer", Fails("Testing", settings), StringComparison.Ordinal);
    }

    [Fact]
    public void ASessionClient_MustAskForOpenid()
    {
        var settings = TwoIssuers();
        settings["Identity:Session:WebOrigin"] = "https://web.example.test";
        settings["Identity:Issuers:customers:Session:ClientId"] = "customers-web";
        settings["Identity:Issuers:customers:Session:Scope"] = "orders:read";

        Assert.Contains("Identity:Issuers:customers:Session:Scope must include openid", Fails("Production", settings), StringComparison.Ordinal);
    }

    [Fact]
    public void TwoValidIssuers_PassValidation_BesideTheFlatDefaultsAppsettingsShips()
    {
        var settings = TwoIssuers();
        settings["Identity:RequireHttpsMetadata"] = "true";
        settings["Identity:ClockSkewSeconds"] = "30";
        settings["Identity:Audience"] = "";
        using var provider = BuildProvider("Production", settings);

        Assert.Equal(2, provider.GetRequiredService<IOptions<IdentityIssuersOptions>>().Value.Issuers.Count);
        Assert.Null(provider.GetRequiredService<IOptions<JwtIdentityOptions>>().Value.Authority);
    }

    private static string Fails(string environmentName, Dictionary<string, string?> settings) =>
        Fails(environmentName, new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

    private static string Fails(string environmentName, IConfigurationRoot configuration)
    {
        using var provider = BuildProvider(environmentName, configuration);
        return Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<IdentityIssuersOptions>>().Value).Message;
    }

    private static ServiceProvider BuildProvider(string environmentName, Dictionary<string, string?> settings) =>
        BuildProvider(environmentName, new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

    private static ServiceProvider BuildProvider(string environmentName, IConfigurationRoot configuration)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(environmentName);

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddJwtIdentity(configuration, environment.Object);
        return services.BuildServiceProvider();
    }
}
