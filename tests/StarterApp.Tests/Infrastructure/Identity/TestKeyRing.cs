using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Infrastructure.Identity;

// A replica's key ring as the API registers it, kept in a folder in place of the blob.
public sealed class TestKeyRing : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly DirectoryInfo? _ownFolder;

    public TestKeyRing(DirectoryInfo? folder = null, IDictionary<string, string?>? settings = null, Action<IServiceCollection, IDataProtectionBuilder>? also = null)
    {
        _ownFolder = folder is null ? Directory.CreateTempSubdirectory("session-key-ring-") : null;
        var services = new ServiceCollection();
        var builder = services.AddBrowserSessionKeyRing(new ConfigurationBuilder().AddInMemoryCollection(settings ?? new Dictionary<string, string?>()).Build())
            .PersistKeysToFileSystem(folder ?? _ownFolder!);
        also?.Invoke(services, builder);
        _services = services.BuildServiceProvider();
    }

    public IServiceProvider Services => _services;

    public BrowserSessionStore Store(IDistributedCache cache, ILogger<BrowserSessionStore>? logger = null) =>
        new(cache, _services.GetRequiredService<IDataProtectionProvider>(), _services.GetRequiredService<IKeyManager>(),
            logger ?? NullLogger<BrowserSessionStore>.Instance);

    public void Dispose()
    {
        _services.Dispose();
        _ownFolder?.Delete(recursive: true);
    }
}
