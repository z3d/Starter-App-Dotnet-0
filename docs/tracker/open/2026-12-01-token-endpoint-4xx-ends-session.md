# Any 4xx from the identity provider's token endpoint during a refresh ends the session and revokes its refresh token

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/IdentityProviderClient.cs` line 73, with `BrowserSessionMiddleware.RefreshAsync` and `EndAsync`. `IdentityProviderRefusedException.Refused` is true for every status from 400 to 499, and the middleware treats a refused refresh as the session having ended at the provider: it ends the session and revokes the refresh token.

A 429 from a busy provider, or a 401 `invalid_client` after the client secret is rotated, is therefore handled as if the provider had withdrawn the session. Every person whose token comes up for refresh while that lasts is signed out and loses their refresh token.

Confirmed by reading the code. Not reproduced against a provider.

A likely fix: treat only a 400 whose body says `invalid_grant` as refused, and treat every other failure as "use the current token while it lasts", which the second catch in `RefreshAsync` already does.
