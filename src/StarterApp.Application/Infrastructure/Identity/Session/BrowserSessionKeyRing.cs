using Azure.Core.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using StarterApp.ServiceDefaults;

namespace StarterApp.Application.Infrastructure.Identity.Session;

public static class BrowserSessionKeyRing
{
    public const string ApplicationName = "starterapp";
    public const string KeyResolverServiceKey = "browser-session-key-ring";

    public static IDataProtectionBuilder AddBrowserSessionKeyRing(this IServiceCollection services, IConfiguration configuration)
    {
        var builder = services.AddDataProtection().SetApplicationName(ApplicationName);

        var blobUri = configuration[$"{BrowserSessionKeyRingOptions.SectionName}:{nameof(BrowserSessionKeyRingOptions.BlobUri)}"];
        if (!string.IsNullOrWhiteSpace(blobUri))
            builder.PersistKeysToAzureBlobStorage(_ => AzureClientAuthentication.CreateBlobClient(new Uri(blobUri)));

        var keyUri = configuration[$"{BrowserSessionKeyRingOptions.SectionName}:{nameof(BrowserSessionKeyRingOptions.KeyVaultKeyUri)}"];
        if (!string.IsNullOrWhiteSpace(keyUri))
        {
            services.AddKeyedSingleton<IKeyEncryptionKeyResolver>(KeyResolverServiceKey, (_, _) => AzureClientAuthentication.CreateKeyResolver());
            builder.ProtectKeysWithAzureKeyVault(keyUri, provider => provider.GetRequiredKeyedService<IKeyEncryptionKeyResolver>(KeyResolverServiceKey));
        }

        return builder;
    }

    public static bool IsHttpsAddress(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.AbsolutePath.Length > 1
        && uri.Query.Length == 0;
}
