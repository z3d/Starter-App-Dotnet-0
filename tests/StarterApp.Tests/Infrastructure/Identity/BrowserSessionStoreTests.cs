using System.Text;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Infrastructure.Identity;

public sealed class BrowserSessionStoreTests : IDisposable
{
    private const string AccessToken = "made-up-access-token.eyJzdWIiOiJzb21lb25lIn0.signature";
    private const string RefreshToken = "made-up-refresh-token-6f1c";
    private const string IdToken = "made-up-id-token-9a3e";
    private const string CodeVerifier = "made-up-pkce-verifier-3b7d0c5e8f1a2d4c6b9e";

    private readonly RecordingCache _cache = new();
    private readonly ListLogger _log = new();
    private readonly TestKeyRing _keyRing = new();

    [Fact]
    public async Task ASession_RoundTrips()
    {
        var store = Store();
        var cookie = BrowserSessionStore.NewSecret();

        await store.SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(30), CancellationToken.None);
        var read = await store.GetSessionAsync(cookie, CancellationToken.None);

        Assert.NotNull(read);
        Assert.Equal(AccessToken, read.AccessToken);
        Assert.Equal(RefreshToken, read.RefreshToken);
        Assert.Equal(IdToken, read.IdToken);
        Assert.Equal("csrf-made-up", read.CsrfToken);
        Assert.Empty(_log.Lines);
    }

    [Fact]
    public async Task ASignIn_RoundTrips()
    {
        var store = Store();
        var state = BrowserSessionStore.NewSecret();

        await store.SaveSignInAsync(state, SignIn(), CancellationToken.None);
        var read = await store.GetSignInAsync(state, CancellationToken.None);

        Assert.NotNull(read);
        Assert.Equal(CodeVerifier, read.CodeVerifier);
        Assert.Equal("/orders", read.ReturnTo);
    }

    [Fact]
    public async Task TheBytesHandedToTheCache_HoldNoTokenAndNoVerifier()
    {
        var store = Store();

        await store.SaveSessionAsync(BrowserSessionStore.NewSecret(), Session(), TimeSpan.FromMinutes(30), CancellationToken.None);
        var session = Encoding.UTF8.GetString(_cache.LastValue!);
        await store.SaveSignInAsync(BrowserSessionStore.NewSecret(), SignIn(), CancellationToken.None);
        var signIn = Encoding.UTF8.GetString(_cache.LastValue!);

        foreach (var secret in new[] { AccessToken, RefreshToken, IdToken, "eyJzdWIiOiJzb21lb25lIn0", "csrf-made-up" })
            Assert.DoesNotContain(secret, session, StringComparison.Ordinal);
        Assert.DoesNotContain(CodeVerifier, signIn, StringComparison.Ordinal);
        Assert.DoesNotContain("AccessToken", session, StringComparison.Ordinal);
        Assert.DoesNotContain("CodeVerifier", signIn, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATamperedSession_IsNoSession_IsRemoved_AndIsLoggedWithoutItsValue()
    {
        var store = Store();
        var cookie = BrowserSessionStore.NewSecret();
        await store.SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(30), CancellationToken.None);
        var key = _cache.LastKey!;
        var tampered = _cache.LastValue!.ToArray();
        tampered[^5] ^= 0x01;
        await _cache.SetAsync(key, tampered, new DistributedCacheEntryOptions());

        Assert.Null(await store.GetSessionAsync(cookie, CancellationToken.None));

        Assert.Null(await _cache.GetAsync(key));
        AssertLoggedOnce("session");
    }

    [Fact]
    public async Task ASessionWrittenUnderAKeyNoLongerInTheRing_IsNoSession_AndIsRemoved()
    {
        var cookie = BrowserSessionStore.NewSecret();
        using var retiredRing = new TestKeyRing();
        await Store(retiredRing).SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(30), CancellationToken.None);
        var key = _cache.LastKey!;

        Assert.Null(await Store().GetSessionAsync(cookie, CancellationToken.None));

        Assert.Null(await _cache.GetAsync(key));
        AssertLoggedOnce("session");
    }

    [Fact]
    public async Task APlainSessionWrittenBeforeEncryption_IsNoSession_AndIsRemoved()
    {
        var store = Store();
        var cookie = BrowserSessionStore.NewSecret();
        await store.SaveSessionAsync(cookie, Session(), TimeSpan.FromMinutes(30), CancellationToken.None);
        var key = _cache.LastKey!;
        await _cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(Session()), new DistributedCacheEntryOptions());

        Assert.Null(await store.GetSessionAsync(cookie, CancellationToken.None));

        Assert.Null(await _cache.GetAsync(key));
        AssertLoggedOnce("session");
    }

    [Fact]
    public async Task ASignInThatCannotBeRead_IsNoSignIn_AndIsRemoved()
    {
        var state = BrowserSessionStore.NewSecret();
        using var retiredRing = new TestKeyRing();
        await Store(retiredRing).SaveSignInAsync(state, SignIn(), CancellationToken.None);
        var key = _cache.LastKey!;

        Assert.Null(await Store().GetSignInAsync(state, CancellationToken.None));

        Assert.Null(await _cache.GetAsync(key));
        AssertLoggedOnce("sign-in");
    }

    [Fact]
    public async Task ASessionValue_CannotBeReadAsASignIn()
    {
        var store = Store();
        var secret = BrowserSessionStore.NewSecret();
        await store.SaveSessionAsync(secret, Session(), TimeSpan.FromMinutes(30), CancellationToken.None);
        var sessionValue = _cache.LastValue!;
        await store.SaveSignInAsync(secret, SignIn(), CancellationToken.None);
        await _cache.SetAsync(_cache.LastKey!, sessionValue, new DistributedCacheEntryOptions());

        Assert.Null(await store.GetSignInAsync(secret, CancellationToken.None));
    }

    public void Dispose() => _keyRing.Dispose();

    private BrowserSessionStore Store(TestKeyRing? keyRing = null) => (keyRing ?? _keyRing).Store(_cache, _log);

    private void AssertLoggedOnce(string kind)
    {
        var line = Assert.Single(_log.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains($"A browser {kind} entry could not be read", line.Message, StringComparison.Ordinal);
        foreach (var secret in new[] { AccessToken, RefreshToken, IdToken, CodeVerifier })
            Assert.DoesNotContain(secret, line.Message, StringComparison.Ordinal);
    }

    private static BrowserSessionRecord Session() => new()
    {
        AccessToken = AccessToken,
        RefreshToken = RefreshToken,
        IdToken = IdToken,
        CsrfToken = "csrf-made-up",
        AccessTokenExpiresAt = DateTimeOffset.UnixEpoch.AddMinutes(5),
        CreatedAt = DateTimeOffset.UnixEpoch,
        LastSeenAt = DateTimeOffset.UnixEpoch,
    };

    private static BrowserSignInRecord SignIn() => new() { CodeVerifier = CodeVerifier, BrowserBinding = "binding", ReturnTo = "/orders" };

    private sealed class RecordingCache : IDistributedCache
    {
        private readonly MemoryDistributedCache _inner = new(Options.Create(new MemoryDistributedCacheOptions()));

        public string? LastKey { get; private set; }

        public byte[]? LastValue { get; private set; }

        public byte[]? Get(string key) => _inner.Get(key);

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => _inner.GetAsync(key, token);

        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => _inner.Set(key, value, options);

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            LastKey = key;
            LastValue = value;
            return _inner.SetAsync(key, value, options, token);
        }

        public void Refresh(string key) => _inner.Refresh(key);

        public Task RefreshAsync(string key, CancellationToken token = default) => _inner.RefreshAsync(key, token);

        public void Remove(string key) => _inner.Remove(key);

        public Task RemoveAsync(string key, CancellationToken token = default) => _inner.RemoveAsync(key, token);
    }

    private sealed class ListLogger : ILogger<BrowserSessionStore>
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add((logLevel, formatter(state, exception)));
    }
}
