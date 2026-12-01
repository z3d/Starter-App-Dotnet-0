# Two requests arriving together in the refresh window may sign the person out

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/BrowserSessionMiddleware.cs` lines 40 to 84. The middleware reads the session, refreshes its token and saves it with no lock and no version check. A page that fires several calls at once in the last seconds of a token's life sends the same refresh token to the provider more than once.

With a provider that rotates refresh tokens, the second call would be answered `invalid_grant`. That request then ends the session and writes the ended record over the first request's fresh tokens. Without rotation, the slower request can still write the older tokens over the newer ones.

The cause is unconfirmed. The missing lock is confirmed by reading the code; the outcome depends on how the provider treats a refresh token used twice, and it was not reproduced. No test sends concurrent requests through the refresh window.

A likely fix: after a refused refresh, read the session again and carry on if another request has already refreshed it, or serialise the refresh per session.
