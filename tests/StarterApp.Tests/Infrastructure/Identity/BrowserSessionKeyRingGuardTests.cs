using Microsoft.Extensions.Options;
using Moq;

namespace StarterApp.Tests.Infrastructure.Identity;

public class BrowserSessionKeyRingGuardTests
{
    private const string BlobUri = "https://madeupaccount.blob.core.windows.net/session-key-ring/keys.xml";
    private const string KeyVaultKeyUri = "https://made-up-vault.vault.azure.net/keys/session-key-ring";

    [Theory]
    [InlineData("Production", "Identity:Session:KeyRing:BlobUri")]
    [InlineData("Production", "Identity:Session:KeyRing:KeyVaultKeyUri")]
    [InlineData("Staging", "Identity:Session:KeyRing:BlobUri")]
    [InlineData("Staging", "Identity:Session:KeyRing:KeyVaultKeyUri")]
    public void Deployed_WithSessionsOn_AndAKeyRingSettingMissing_TheApiRefusesToStart_NamingIt(string environmentName, string missing)
    {
        var settings = Sessions();
        settings.Remove(missing);
        using var provider = BuildProvider(environmentName, settings);

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains($"{missing} is required outside Development or Testing", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deployed_WithSessionsOn_AndBothKeyRingSettingsMissing_TheApiNamesBoth()
    {
        var settings = Sessions();
        settings.Remove("Identity:Session:KeyRing:BlobUri");
        settings.Remove("Identity:Session:KeyRing:KeyVaultKeyUri");
        using var provider = BuildProvider("Production", settings);

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains("Identity:Session:KeyRing:BlobUri is required", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Identity:Session:KeyRing:KeyVaultKeyUri is required", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Production", "Identity:Session:KeyRing:BlobUri")]
    [InlineData("Production", "Identity:Session:KeyRing:KeyVaultKeyUri")]
    [InlineData("Staging", "Identity:Session:KeyRing:BlobUri")]
    [InlineData("Staging", "Identity:Session:KeyRing:KeyVaultKeyUri")]
    public void Deployed_OnTheIssuerList_WithAnIssuerThatKeepsSessions_AndAKeyRingSettingMissing_TheApiRefusesToStart_NamingIt(string environmentName, string missing)
    {
        var settings = IssuerListSessions();
        settings.Remove(missing);
        using var provider = BuildProvider(environmentName, settings);

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains($"{missing} is required outside Development or Testing", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Deployed_OnTheIssuerList_WithBothKeyRingSettings_TheApiStarts()
    {
        using var provider = BuildProvider("Production", IssuerListSessions());

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    [Fact]
    public void Deployed_OnTheIssuerList_WithNoIssuerKeepingSessions_NeedsNoKeyRing()
    {
        var settings = IssuerListSessions();
        foreach (var key in settings.Keys.Where(key => key.Contains(":Session:", StringComparison.Ordinal)).ToList())
            settings.Remove(key);
        using var provider = BuildProvider("Production", settings);

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    [Fact]
    public void Deployed_WithBothKeyRingSettings_TheApiStarts()
    {
        using var provider = BuildProvider("Production", Sessions());

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    [Fact]
    public void Deployed_WithSessionsOff_NeedsNoKeyRing()
    {
        using var provider = BuildProvider("Production", new Dictionary<string, string?>
        {
            ["Identity:Authority"] = "https://idp.example.com/realms/starterapp",
            ["Identity:Audience"] = "starterapp-api",
        });

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Locally_TheDefaultKeyRingIsAccepted(string environmentName)
    {
        var settings = Sessions();
        settings.Remove("Identity:Session:KeyRing:BlobUri");
        settings.Remove("Identity:Session:KeyRing:KeyVaultKeyUri");
        settings["Identity:Session:WebOrigin"] = "http://localhost:5173";
        using var provider = BuildProvider(environmentName, settings);

        provider.GetRequiredService<IStartupValidator>().Validate();
    }

    [Theory]
    [InlineData("Identity:Session:KeyRing:BlobUri", "https://madeupaccount.blob.core.windows.net/session-key-ring/keys.xml?sv=2024&sig=made-up", "https address of the key ring's blob")]
    [InlineData("Identity:Session:KeyRing:BlobUri", "http://madeupaccount.blob.core.windows.net/session-key-ring/keys.xml", "https address of the key ring's blob")]
    [InlineData("Identity:Session:KeyRing:BlobUri", "session-key-ring/keys.xml", "https address of the key ring's blob")]
    [InlineData("Identity:Session:KeyRing:KeyVaultKeyUri", "made-up-vault/keys/session-key-ring", "https identifier of the Key Vault key")]
    [InlineData("Identity:Session:KeyRing:KeyVaultKeyUri", "https://made-up-vault.vault.azure.net/", "https identifier of the Key Vault key")]
    [InlineData("Identity:Session:KeyRing:KeyVaultKeyUri", "https://REPLACE-ME.vault.azure.net/keys/session-key-ring", "REPLACE-ME placeholder")]
    public void AMalformedKeyRingSetting_IsRefusedEverywhere(string key, string value, string expected)
    {
        var settings = Sessions();
        settings[key] = value;
        settings["Identity:Session:WebOrigin"] = "http://localhost:5173";
        using var provider = BuildProvider("Development", settings);

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
    }

    private static Dictionary<string, string?> Sessions() => new()
    {
        ["Identity:Authority"] = "https://idp.example.com/realms/starterapp",
        ["Identity:Audience"] = "starterapp-api",
        ["Identity:Session:ClientId"] = "starterapp-session",
        ["Identity:Session:ClientSecret"] = "made-up-secret",
        ["Identity:Session:WebOrigin"] = "https://app.example.com",
        ["Identity:Session:KeyRing:BlobUri"] = BlobUri,
        ["Identity:Session:KeyRing:KeyVaultKeyUri"] = KeyVaultKeyUri,
    };

    private static Dictionary<string, string?> IssuerListSessions() => new()
    {
        ["Identity:DefaultIssuer"] = "staff",
        ["Identity:Issuers:staff:Authority"] = "https://staff.example.com/realms/starterapp",
        ["Identity:Issuers:staff:Audience"] = "starterapp-api",
        ["Identity:Issuers:customers:Authority"] = "https://customers.example.com/",
        ["Identity:Issuers:customers:Audience"] = "starterapp-api",
        ["Identity:Issuers:customers:Session:ClientId"] = "customers-session",
        ["Identity:Issuers:customers:Session:ClientSecret"] = "made-up-secret",
        ["Identity:Session:WebOrigin"] = "https://app.example.com",
        ["Identity:Session:KeyRing:BlobUri"] = BlobUri,
        ["Identity:Session:KeyRing:KeyVaultKeyUri"] = KeyVaultKeyUri,
    };

    private static ServiceProvider BuildProvider(string environmentName, Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(environmentName);

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddJwtIdentity(configuration, environment.Object);
        return services.BuildServiceProvider();
    }
}
