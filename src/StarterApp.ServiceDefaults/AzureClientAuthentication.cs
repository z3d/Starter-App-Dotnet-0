using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Azure.Security.KeyVault.Keys.Cryptography;
using Azure.Storage.Blobs;
using StackExchange.Redis;

namespace StarterApp.ServiceDefaults;

// The shape of the setting picks the credential. A key or password is used as given. A bare endpoint means the hosting identity.
public static class AzureClientAuthentication
{
    public static bool UsesManagedIdentity(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return !value.Contains("AccountKey=", StringComparison.OrdinalIgnoreCase) &&
               !value.Contains("SharedAccessKey=", StringComparison.OrdinalIgnoreCase) &&
               !value.Contains("password=", StringComparison.OrdinalIgnoreCase) &&
               !value.Contains("SharedAccessSignature=", StringComparison.OrdinalIgnoreCase) &&
               !value.Contains("UseDevelopmentStorage=", StringComparison.OrdinalIgnoreCase) &&
               !value.Contains("UseDevelopmentEmulator=", StringComparison.OrdinalIgnoreCase);
    }

    public static string Describe(string? value) =>
        UsesManagedIdentity(value) ? "managed identity (Entra token)" : "connection string";

    public static BlobServiceClient CreateBlobServiceClient(string value, TokenCredential? credential = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return UsesManagedIdentity(value)
            ? new BlobServiceClient(Endpoint(value), credential ?? new DefaultAzureCredential())
            : new BlobServiceClient(value);
    }

    // One blob addressed by its full URI, by the hosting identity only: a SAS in the address would be a key.
    public static BlobClient CreateBlobClient(Uri blobUri, TokenCredential? credential = null)
    {
        ArgumentNullException.ThrowIfNull(blobUri);
        if (!string.IsNullOrEmpty(blobUri.Query))
            throw new InvalidOperationException("A blob reached by the hosting identity is named by its address alone, with no query string.");

        return new BlobClient(blobUri, credential ?? new DefaultAzureCredential());
    }

    public static KeyResolver CreateKeyResolver(TokenCredential? credential = null) =>
        new(credential ?? new DefaultAzureCredential());

    public static ServiceBusClient CreateServiceBusClient(string value, TokenCredential? credential = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return UsesManagedIdentity(value)
            ? new ServiceBusClient(Endpoint(value).Host, credential ?? new DefaultAzureCredential())
            : new ServiceBusClient(value);
    }

    // Gets an Entra token for Azure Redis, which has access keys turned off. The hook that calls this is synchronous, so it blocks once at start-up.
    public static void ConfigureRedis(ConfigurationOptions options, TokenCredential? credential = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!string.IsNullOrEmpty(options.Password) || !options.EndPoints.Any(IsAzureRedisHost))
            return;

        options.ConfigureForAzureWithTokenCredentialAsync(credential ?? new DefaultAzureCredential()).GetAwaiter().GetResult();
    }

    internal static bool IsAzureRedisHost(System.Net.EndPoint endPoint) =>
        endPoint is System.Net.DnsEndPoint dns &&
        (dns.Host.EndsWith(".redis.azure.net", StringComparison.OrdinalIgnoreCase) ||
         dns.Host.EndsWith(".redis.cache.windows.net", StringComparison.OrdinalIgnoreCase));

    // Accepts a full URL, an Endpoint=sb://... connection string, or a bare namespace name.
    internal static Uri Endpoint(string value)
    {
        var endpoint = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => part.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase) ? part["Endpoint=".Length..] : part)
            .First();

        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
            return uri;

        if (Uri.TryCreate($"https://{endpoint}", UriKind.Absolute, out uri) && uri.Host.Length > 0)
            return uri;

        throw new InvalidOperationException($"'{value}' is neither a connection string nor an endpoint.");
    }
}
