using Azure.Core.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Infrastructure.Identity;

public sealed class BrowserSessionKeyRingTests : IDisposable
{
    private const string KeyVaultKeyUri = StandInVault.KeyVaultKeyUri;

    private readonly DirectoryInfo _sharedRing = Directory.CreateTempSubdirectory("session-key-ring-");
    private readonly DirectoryInfo _otherRing = Directory.CreateTempSubdirectory("session-key-ring-");
    private readonly IDistributedCache _cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    [Fact]
    public async Task TwoReplicasSharingAKeyRing_ReadEachOthersSessions()
    {
        using var first = new TestKeyRing(_sharedRing);
        using var second = new TestKeyRing(_sharedRing);
        var cookie = BrowserSessionStore.NewSecret();

        await first.Store(_cache).SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(5), CancellationToken.None);

        Assert.Equal("made-up", (await second.Store(_cache).GetSessionAsync(cookie, CancellationToken.None))?.AccessToken);
    }

    [Fact]
    public async Task TwoReplicasWithDifferentKeyRings_CannotReadEachOthersSessions()
    {
        using var first = new TestKeyRing(_sharedRing);
        using var second = new TestKeyRing(_otherRing);
        var cookie = BrowserSessionStore.NewSecret();

        await first.Store(_cache).SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(5), CancellationToken.None);

        Assert.Null(await second.Store(_cache).GetSessionAsync(cookie, CancellationToken.None));
    }

    [Fact]
    public async Task AnotherApplicationSharingTheKeyRing_CannotReadTheSessions()
    {
        using var ours = new TestKeyRing(_sharedRing);
        using var theirs = new TestKeyRing(_sharedRing, also: (_, builder) => builder.SetApplicationName("another-application"));
        var cookie = BrowserSessionStore.NewSecret();

        await ours.Store(_cache).SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(5), CancellationToken.None);

        Assert.Null(await theirs.Store(_cache).GetSessionAsync(cookie, CancellationToken.None));
    }

    [Fact]
    public void TheApplicationName_IsSetExplicitly()
    {
        using var replica = new TestKeyRing(_sharedRing);

        Assert.Equal(BrowserSessionKeyRing.ApplicationName, replica.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value.ApplicationDiscriminator);
    }

    [Fact]
    public async Task TheVaultKey_WrapsTheKeyRingAtRest_AndIsCalledWhenTheRingLoads_NeverPerRead()
    {
        var vault = new StandInVault();
        using var first = Replica(vault);
        var cookie = BrowserSessionStore.NewSecret();
        await first.Store(_cache).SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(5), CancellationToken.None);

        for (var read = 0; read < 1000; read++)
            Assert.NotNull(await first.Store(_cache).GetSessionAsync(cookie, CancellationToken.None));

        var keyFile = await File.ReadAllTextAsync(Assert.Single(_sharedRing.GetFiles("key-*.xml")).FullName);
        Assert.Contains(KeyVaultKeyUri, keyFile, StringComparison.Ordinal);
        Assert.DoesNotContain("<masterKey", keyFile, StringComparison.Ordinal);
        Assert.Equal(1, vault.Wraps);
        Assert.InRange(vault.Unwraps, 0, 1);

        using var restarted = Replica(vault);
        var unwrapsBefore = vault.Unwraps;
        for (var read = 0; read < 1000; read++)
            Assert.NotNull(await restarted.Store(_cache).GetSessionAsync(cookie, CancellationToken.None));

        Assert.Equal(unwrapsBefore + 1, vault.Unwraps);
        Assert.Equal(1, vault.Wraps);
    }

    [Fact]
    public async Task WhileTheVaultCannotBeReached_ALiveSessionIsKept_AndServedOnceItIsBack()
    {
        var vault = new StandInVault();
        using var first = Replica(vault);
        var cookie = BrowserSessionStore.NewSecret();
        await first.Store(_cache).SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(5), CancellationToken.None);

        vault.Down = true;
        using var restarted = Replica(vault);
        var store = restarted.Store(_cache);
        await Assert.ThrowsAsync<BrowserSessionKeyRingUnavailableException>(() => store.GetSessionAsync(cookie, CancellationToken.None));

        vault.Down = false;
        Assert.Equal("made-up", (await store.GetSessionAsync(cookie, CancellationToken.None))?.AccessToken);
    }

    [Fact]
    public async Task WhileTheVaultCannotBeReached_ANewSessionCannotBeSaved_AndSavesOnceItIsBack()
    {
        var vault = new StandInVault();
        using (var first = Replica(vault))
            await first.Store(_cache).SaveSessionAsync(BrowserSessionStore.NewSecret(), Session(), TimeSpan.FromMinutes(5), CancellationToken.None);

        vault.Down = true;
        using var restarted = Replica(vault);
        var store = restarted.Store(_cache);
        var cookie = BrowserSessionStore.NewSecret();
        await Assert.ThrowsAsync<BrowserSessionKeyRingUnavailableException>(() => store.SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(5), CancellationToken.None));

        vault.Down = false;
        await store.SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(5), CancellationToken.None);
        Assert.Equal("made-up", (await store.GetSessionAsync(cookie, CancellationToken.None))?.AccessToken);
    }

    [Fact]
    public void WithNoKeyRingSettings_TheFrameworksDefaultKeyRingIsLeftInPlace()
    {
        var services = new ServiceCollection();
        services.AddBrowserSessionKeyRing(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var keyManagement = provider.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        Assert.Null(keyManagement.XmlRepository);
        Assert.Null(keyManagement.XmlEncryptor);
        Assert.Null(provider.GetKeyedService<IKeyEncryptionKeyResolver>(BrowserSessionKeyRing.KeyResolverServiceKey));
    }

    [Fact]
    public void WithBothSettings_TheBlobAndTheVaultKeyAreUsed()
    {
        var services = new ServiceCollection();
        services.AddBrowserSessionKeyRing(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:Session:KeyRing:BlobUri"] = "https://madeupaccount.blob.core.windows.net/session-key-ring/keys.xml",
            ["Identity:Session:KeyRing:KeyVaultKeyUri"] = KeyVaultKeyUri,
        }).Build());
        using var provider = services.BuildServiceProvider();

        var keyManagement = provider.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        Assert.Equal("AzureBlobXmlRepository", keyManagement.XmlRepository?.GetType().Name);
        Assert.Equal("AzureKeyVaultXmlEncryptor", keyManagement.XmlEncryptor?.GetType().Name);
        Assert.Equal("KeyResolver", provider.GetRequiredKeyedService<IKeyEncryptionKeyResolver>(BrowserSessionKeyRing.KeyResolverServiceKey).GetType().Name);
    }

    public void Dispose()
    {
        _sharedRing.Delete(recursive: true);
        _otherRing.Delete(recursive: true);
    }

    private TestKeyRing Replica(StandInVault vault) => vault.Replica(_sharedRing);

    private static BrowserSessionRecord Session() => new() { AccessToken = "made-up", CsrfToken = "csrf" };
}
