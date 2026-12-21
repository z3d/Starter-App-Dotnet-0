using Azure.Core.Cryptography;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Infrastructure.Identity;

public sealed class StandInVault : IKeyEncryptionKeyResolver, IKeyEncryptionKey
{
    public const string KeyVaultKeyUri = "https://made-up-vault.vault.azure.net/keys/session-key-ring";

    private int _wraps;
    private int _unwraps;

    public int Wraps => _wraps;

    public int Unwraps => _unwraps;

    public bool Down { get; set; }

    public string KeyId => KeyVaultKeyUri;

    // A replica whose key ring is kept in the folder and wrapped by this vault's key.
    public TestKeyRing Replica(DirectoryInfo ring) =>
        new(ring, new Dictionary<string, string?> { ["Identity:Session:KeyRing:KeyVaultKeyUri"] = KeyVaultKeyUri },
            (services, _) => services.AddKeyedSingleton<IKeyEncryptionKeyResolver>(BrowserSessionKeyRing.KeyResolverServiceKey, this));

    public IKeyEncryptionKey Resolve(string keyId, CancellationToken cancellationToken = default) =>
        keyId == KeyVaultKeyUri ? this : throw new InvalidOperationException($"No key {keyId} in the stand-in vault.");

    public Task<IKeyEncryptionKey> ResolveAsync(string keyId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Resolve(keyId, cancellationToken));

    public byte[] WrapKey(string algorithm, ReadOnlyMemory<byte> key, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _wraps);
        return Down ? throw new InvalidOperationException("The stand-in vault cannot be reached.") : Flip(key);
    }

    public Task<byte[]> WrapKeyAsync(string algorithm, ReadOnlyMemory<byte> key, CancellationToken cancellationToken = default) =>
        Task.FromResult(WrapKey(algorithm, key, cancellationToken));

    public byte[] UnwrapKey(string algorithm, ReadOnlyMemory<byte> encryptedKey, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _unwraps);
        return Down ? throw new InvalidOperationException("The stand-in vault cannot be reached.") : Flip(encryptedKey);
    }

    public Task<byte[]> UnwrapKeyAsync(string algorithm, ReadOnlyMemory<byte> encryptedKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(UnwrapKey(algorithm, encryptedKey, cancellationToken));

    private static byte[] Flip(ReadOnlyMemory<byte> bytes) => [.. bytes.ToArray().Select(value => (byte)(value ^ 0x5A))];
}
