using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Postgres;
using Microsoft.Extensions.Options;
using Npgsql;

namespace StarterApp.Application.Infrastructure.Identity.Session;

public sealed class BrowserSessionStore
{
    private const string SessionPrefix = "starterapp:browser-session:";
    private const string SignInPrefix = "starterapp:browser-sign-in:";
    public static readonly TimeSpan SignInLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan EndedSessionLifetime = TimeSpan.FromMinutes(10);
    public const string CacheServiceKey = "browser-sessions";
    public const string TableName = "browser_sessions";
    public const string SessionPurpose = "StarterApp.BrowserSession.v1";
    public const string SignInPurpose = "StarterApp.BrowserSignIn.v1";
    private const uint ProtectedPayloadMagic = 0x09F0C9F0;

    private readonly IDistributedCache _cache;
    private readonly IDataProtector _sessions;
    private readonly IDataProtector _signIns;
    private readonly IKeyManager _keyManager;
    private readonly ILogger<BrowserSessionStore> _logger;

    public BrowserSessionStore(
        [FromKeyedServices(CacheServiceKey)] IDistributedCache cache,
        IDataProtectionProvider dataProtection,
        IKeyManager keyManager,
        ILogger<BrowserSessionStore> logger)
    {
        _cache = cache;
        _sessions = dataProtection.CreateProtector(SessionPurpose);
        _signIns = dataProtection.CreateProtector(SignInPurpose);
        _keyManager = keyManager;
        _logger = logger;
    }

    public static PostgresCache CreatePostgresCache(NpgsqlDataSource dataSource, TimeProvider timeProvider) =>
        new(Options.Create(new PostgresCacheOptions
        {
            DataSource = dataSource,
            SchemaName = "public",
            TableName = TableName,
            CreateIfNotExists = false,
            UseWAL = false,
            TimeProvider = timeProvider,
        }));

    public static string NewSecret() => Base64UrlTextEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public Task<BrowserSessionRecord?> GetSessionAsync(string cookieValue, CancellationToken cancellationToken) =>
        GetAsync<BrowserSessionRecord>(SessionPrefix + Hash(cookieValue), _sessions, "session", cancellationToken);

    public Task SaveSessionAsync(string cookieValue, BrowserSessionRecord session, TimeSpan lifetime, CancellationToken cancellationToken) =>
        SetAsync(SessionPrefix + Hash(cookieValue), session, _sessions, "session", lifetime, cancellationToken);

    public Task RemoveSessionAsync(string cookieValue, CancellationToken cancellationToken) =>
        _cache.RemoveAsync(SessionPrefix + Hash(cookieValue), cancellationToken);

    public Task<BrowserSignInRecord?> GetSignInAsync(string state, CancellationToken cancellationToken) =>
        GetAsync<BrowserSignInRecord>(SignInPrefix + Hash(state), _signIns, "sign-in", cancellationToken);

    public Task SaveSignInAsync(string state, BrowserSignInRecord signIn, CancellationToken cancellationToken) =>
        SetAsync(SignInPrefix + Hash(state), signIn, _signIns, "sign-in", SignInLifetime, cancellationToken);

    public Task RemoveSignInAsync(string state, CancellationToken cancellationToken) =>
        _cache.RemoveAsync(SignInPrefix + Hash(state), cancellationToken);

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private async Task<T?> GetAsync<T>(string key, IDataProtector protector, string kind, CancellationToken cancellationToken) where T : class
    {
        var bytes = await _cache.GetAsync(key, cancellationToken);
        if (bytes is null)
            return null;

        try
        {
            return JsonSerializer.Deserialize<T>(protector.Unprotect(bytes));
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            if (exception is CryptographicException && ItsKeyIsInTheRingButCannotBeUsedNow(bytes))
                throw KeyRingUnavailable(exception, kind);

            _logger.LogWarning("A browser {EntryKind} entry could not be read ({Reason}); it was removed, so the person signs in again",
                kind, exception.GetType().Name);
            await _cache.RemoveAsync(key, CancellationToken.None);
            return null;
        }
    }

    // A protected payload starts with a 4-byte magic number and the 16-byte id of the key that protected it.
    private bool ItsKeyIsInTheRingButCannotBeUsedNow(byte[] value)
    {
        if (value.Length < 20 || BinaryPrimitives.ReadUInt32BigEndian(value) != ProtectedPayloadMagic)
            return false;

        var keyId = new Guid(value.AsSpan(4, 16));
        try
        {
            var key = _keyManager.GetAllKeys().FirstOrDefault(candidate => candidate.KeyId == keyId && !candidate.IsRevoked);
            return key is not null && key.CreateEncryptor() is null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return true;
        }
    }

    private BrowserSessionKeyRingUnavailableException KeyRingUnavailable(Exception exception, string kind)
    {
        _logger.LogError(exception, "The session key ring could not be used for a browser {EntryKind} entry; the entry is kept and the request answers 503", kind);
        return new BrowserSessionKeyRingUnavailableException(exception);
    }

    private Task SetAsync<T>(string key, T value, IDataProtector protector, string kind, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        byte[] protectedValue;
        try
        {
            protectedValue = protector.Protect(JsonSerializer.SerializeToUtf8Bytes(value));
        }
        catch (CryptographicException exception)
        {
            throw KeyRingUnavailable(exception, kind);
        }

        return _cache.SetAsync(key, protectedValue, new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = lifetime }, cancellationToken);
    }
}
