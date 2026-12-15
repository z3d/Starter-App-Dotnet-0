using Microsoft.Extensions.Options;

namespace StarterApp.Application.Infrastructure.Identity.Session;

internal sealed class BrowserSessionMiddleware
{
    private static readonly object SessionKey = new();
    private static readonly TimeSpan LastSeenResolution = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RefreshRetryDelay = TimeSpan.FromSeconds(10);
    private static readonly SemaphoreSlim[] RefreshGates = [.. Enumerable.Range(0, 128).Select(_ => new SemaphoreSlim(1, 1))];

    private readonly RequestDelegate _next;

    public BrowserSessionMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public static BrowserSessionRecord? CurrentSession(HttpContext context) =>
        context.Items.TryGetValue(SessionKey, out var session) ? session as BrowserSessionRecord : null;

    public async Task InvokeAsync(
        HttpContext context,
        BrowserSessionStore store,
        IdentityProviderClient provider,
        IOptions<BrowserSessionOptions> sessionOptions,
        IdentityIssuers issuers,
        TimeProvider timeProvider,
        ILogger<BrowserSessionMiddleware> logger)
    {
        var options = sessionOptions.Value;
        var cookie = context.Request.Cookies[BrowserSessionCookies.Session];
        if (!issuers.AnySession
            || string.IsNullOrEmpty(cookie)
            || context.Request.Headers.ContainsKey("Authorization")
            || BrowserSessionEndpoints.IsSessionRoute(context.Request.Path))
        {
            await _next(context);
            return;
        }

        var cancellationToken = context.RequestAborted;
        var session = await store.GetSessionAsync(cookie, cancellationToken);
        if (session is not { EndedBecause: null })
        {
            await WithoutSessionAsync(context, session);
            return;
        }

        if (BrowserSessionEndpoints.IssuerOf(session, issuers) is not { } signedInWith)
        {
            logger.LogInformation("A browser session's issuer {SessionIssuer} is no longer configured; the session has ended and its tokens were sent nowhere", session.Issuer);
            await EndAsync(cookie, session, "expired", store, provider, signedInWith: null, logger, cancellationToken);
            context.Response.Headers[BrowserSessionEndpoints.EndedHeader] = "expired";
            await _next(context);
            return;
        }

        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method)
            && !BrowserSessionEndpoints.SameSecret(context.Request.Headers[BrowserSessionEndpoints.CsrfHeader].ToString(), session.CsrfToken))
        {
            await BrowserSessionEndpoints.CsrfRefused().ExecuteAsync(context);
            return;
        }

        var now = timeProvider.GetUtcNow();
        var endReason = now - session.LastSeenAt > TimeSpan.FromMinutes(options.IdleMinutes) ? "idle"
            // >=, not >: at exactly MaxHours the save below would ask the cache for a zero lifetime, which it refuses.
            : now - session.CreatedAt >= TimeSpan.FromHours(options.MaxHours) ? "expired"
            : null;

        if (endReason is null && RefreshIsDue(session, now, options))
        {
            (session, endReason) = await RefreshOneAtATimeAsync(cookie, store, provider, signedInWith, options, now, logger, cancellationToken);
            if (session is not { EndedBecause: null })
            {
                await WithoutSessionAsync(context, session);
                return;
            }
        }

        if (endReason is not null)
        {
            await EndAsync(cookie, session, endReason, store, provider, signedInWith, logger, cancellationToken);
            context.Response.Headers[BrowserSessionEndpoints.EndedHeader] = endReason;
            await _next(context);
            return;
        }

        if (now - session.LastSeenAt >= LastSeenResolution)
        {
            session.LastSeenAt = now;
            await store.SaveSessionAsync(cookie, session, session.CreatedAt.AddHours(options.MaxHours) - now, cancellationToken);
        }

        context.Items[SessionKey] = session;
        context.Request.Headers.Authorization = $"Bearer {session.AccessToken}";
        await _next(context);
    }

    private async Task WithoutSessionAsync(HttpContext context, BrowserSessionRecord? session)
    {
        if (session?.EndedBecause is { } ended)
            context.Response.Headers[BrowserSessionEndpoints.EndedHeader] = ended;
        else
            context.Response.Cookies.Delete(BrowserSessionCookies.Session, BrowserSessionCookies.ForSession());
        await _next(context);
    }

    private static bool RefreshIsDue(BrowserSessionRecord session, DateTimeOffset now, BrowserSessionOptions options) =>
        session.AccessTokenExpiresAt - now <= TimeSpan.FromSeconds(options.RefreshBeforeExpirySeconds)
        && !(now - session.RefreshFailedAt < RefreshRetryDelay);

    // Read again inside the gate and after a refusal: a request that got there first, here or on another instance, has already spent this refresh token.
    private static async Task<(BrowserSessionRecord? Session, string? EndReason)> RefreshOneAtATimeAsync(
        string cookie, BrowserSessionStore store, IdentityProviderClient provider, IdentityIssuer signedInWith, BrowserSessionOptions options, DateTimeOffset now,
        Microsoft.Extensions.Logging.ILogger logger, CancellationToken cancellationToken)
    {
        var gate = RefreshGates[(uint)string.GetHashCode(cookie, StringComparison.Ordinal) % RefreshGates.Length];
        await gate.WaitAsync(cancellationToken);
        try
        {
            var session = await store.GetSessionAsync(cookie, cancellationToken);
            if (session is not { EndedBecause: null } || !RefreshIsDue(session, now, options))
                return (session, null);

            var endReason = await RefreshAsync(session, provider, signedInWith, now, logger, cancellationToken);
            if (endReason is null)
            {
                session.LastSeenAt = now;
                await store.SaveSessionAsync(cookie, session, session.CreatedAt.AddHours(options.MaxHours) - now, cancellationToken);
                return (session, null);
            }

            var stored = await store.GetSessionAsync(cookie, cancellationToken);
            return stored is null || stored.EndedBecause is not null || stored.RefreshToken != session.RefreshToken ? (stored, null) : (session, endReason);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<string?> RefreshAsync(
        BrowserSessionRecord session, IdentityProviderClient provider, IdentityIssuer signedInWith, DateTimeOffset now, Microsoft.Extensions.Logging.ILogger logger, CancellationToken cancellationToken)
    {
        if (session.RefreshToken is null)
            return session.AccessTokenExpiresAt <= now ? "expired" : null;

        try
        {
            var tokens = await provider.RefreshAsync(signedInWith, session.RefreshToken, cancellationToken);
            session.AccessToken = tokens.AccessToken;
            session.RefreshToken = tokens.RefreshToken ?? session.RefreshToken;
            session.IdToken = tokens.IdToken ?? session.IdToken;
            session.AccessTokenExpiresAt = now.AddSeconds(tokens.ExpiresInSeconds);
            session.RefreshFailedAt = null;
            return null;
        }
        catch (IdentityProviderRefusedException ex) when (ex.Refused)
        {
            logger.LogInformation("The identity provider refused to refresh a browser session; it has ended there");
            return "expired";
        }
        catch (Exception ex) when (IdentityProviderClient.Failed(ex, cancellationToken))
        {
            logger.LogWarning(ex, "A browser session's token could not be refreshed; the current one is used while it lasts");
            session.RefreshFailedAt = now;
            return null;
        }
    }

    private static async Task EndAsync(
        string cookie, BrowserSessionRecord session, string reason, BrowserSessionStore store, IdentityProviderClient provider, IdentityIssuer? signedInWith, Microsoft.Extensions.Logging.ILogger logger,
        CancellationToken cancellationToken)
    {
        var refreshToken = session.RefreshToken;
        session.EndedBecause = reason;
        session.AccessToken = null;
        session.RefreshToken = null;
        await store.SaveSessionAsync(cookie, session, BrowserSessionStore.EndedSessionLifetime, cancellationToken);
        if (refreshToken is null || signedInWith is null)
            return;

        try
        {
            await provider.RevokeAsync(signedInWith, refreshToken, cancellationToken);
        }
        catch (Exception ex) when (IdentityProviderClient.Failed(ex, cancellationToken))
        {
            logger.LogWarning(ex, "An ended browser session's refresh token could not be revoked");
        }
    }
}
