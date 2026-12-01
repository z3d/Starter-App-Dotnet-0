# Any 4xx from the identity provider's token endpoint during a refresh ends the session and revokes its refresh token

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/IdentityProviderClient.cs` line 73, with `BrowserSessionMiddleware.RefreshAsync` and `EndAsync`. `IdentityProviderRefusedException.Refused` is true for every status from 400 to 499, and the middleware treats a refused refresh as the session having ended at the provider: it ends the session and revokes the refresh token.

A 429 from a busy provider, or a 401 `invalid_client` after the client secret is rotated, is therefore handled as if the provider had withdrawn the session. Every person whose token comes up for refresh while that lasts is signed out and loses their refresh token.

Confirmed by reading the code. Not reproduced against a provider.

A likely fix: treat only a 400 whose body says `invalid_grant` as refused, and treat every other failure as "use the current token while it lasts", which the second catch in `RefreshAsync` already does.

## What was wrong

`IdentityProviderClient.RequestTokensAsync` called every 4xx a refusal. It now calls a failed token request a refusal only when the status is 400 and the JSON body's `error` is `invalid_grant`, the one answer that says the grant itself is spent (RFC 6749, section 5.2). Any other failure, including a 400 with another error or a body that is not JSON, is left to the middleware's second catch, which keeps the session and uses the current token while it lasts. The sign-in callback's code exchange catches the exception whatever it says and still answers 502, and revocation never used this path, so neither changed.

`BrowserSessionTests.ARefreshTheProviderCouldNotServe_LeavesTheSessionSignedIn_AndItsRefreshTokenUnrevoked` covers a 429, a 401 `invalid_client`, a 400 `invalid_request` and a 400 that is not JSON: the request is answered, no revocation is sent, and the next refresh still uses the same refresh token. All four cases failed before the change. The existing test for a refused refresh, which answers 400 `invalid_grant`, still ends the session. Run against the test's stub token endpoint only, not against a real provider.
