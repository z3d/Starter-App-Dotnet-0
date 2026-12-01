# Two requests arriving together in the refresh window may sign the person out

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/BrowserSessionMiddleware.cs` lines 40 to 84. The middleware reads the session, refreshes its token and saves it with no lock and no version check. A page that fires several calls at once in the last seconds of a token's life sends the same refresh token to the provider more than once.

With a provider that rotates refresh tokens, the second call would be answered `invalid_grant`. That request then ends the session and writes the ended record over the first request's fresh tokens. Without rotation, the slower request can still write the older tokens over the newer ones.

The cause is unconfirmed. The missing lock is confirmed by reading the code; the outcome depends on how the provider treats a refresh token used twice, and it was not reproduced. No test sends concurrent requests through the refresh window.

A likely fix: after a refused refresh, read the session again and carry on if another request has already refreshed it, or serialise the refresh per session.

## What was wrong

`BrowserSessionMiddleware` read the session, refreshed its token and saved it with nothing between two requests doing the same. It now refreshes one request at a time for a session: a request whose token is due takes one of 128 in-process gates chosen by the session cookie's hash, reads the session again, and skips the refresh when a request ahead of it has already done it. The refreshed session is saved before the gate is released. When the provider refuses a refresh, the middleware reads the session once more before ending it, and carries on with the stored tokens if their refresh token is no longer the one it tried; that covers a second instance of the API, which the in-process gate cannot. A session that was signed out or ended while the request waited is treated as it is at the top of the middleware.

Because requests for one session now wait for each other, a refresh that fails without a refusal is not tried again for ten seconds (`BrowserSessionRecord.RefreshFailedAt`), so a page's requests do not queue one behind another on a provider that is down.

Three tests in `BrowserSessionTests` failed before the change and pass after it. `TwoRequestsInTheRefreshWindow_RefreshOnce_AndNeitherEndsTheSession` holds the stub token endpoint's answer while a second request arrives, with refresh tokens made single use: one refresh is sent and both requests are answered. `ARefusedRefresh_ThatFindsAnotherInstanceAlreadyRefreshed_CarriesOnWithTheStoredTokens` writes newer tokens to the store while the refresh is being refused. `ARefreshTheProviderCouldNotServe_...` now also checks that the next request does not ask the provider again inside the ten seconds.

Not done, and still unconfirmed: the defect was never reproduced against a real provider, so how Keycloak or Auth0 answers a refresh token used twice rests on their documentation of rotation, not on a run here. Not covered: a request that read the session just before the refresh window opened and saves its last-seen time just after another request refreshed can still write the older tokens back, because the store has no version check; the gate is in-process, so two instances can still both send the same refresh token, and the one refused then relies on the read before ending. The gates are shared by hash, so two sessions on the same gate wait for each other's refresh.
