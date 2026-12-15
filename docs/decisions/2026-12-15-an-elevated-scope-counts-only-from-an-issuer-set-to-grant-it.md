# An elevated scope counts only from an issuer set to grant it

- **Date:** 2026-12-15
- **Decided by:** the owner's brief for a review fix, on 15 December 2026; which scopes count as elevated was chosen by the agent that built it and is the owner's to confirm
- **Status:** Accepted

Each issuer has a setting, `Identity:Issuers:<name>:GrantsElevatedScopes`. Unset, it is true for the default issuer and false for every other one. When `JwtIdentityMiddleware` maps a validated token, the scopes in `ElevatedScopes.All` are dropped from the identity unless the token's issuer grants them, so `ICurrentUser`, every `RequireScope` check and `GET /api/auth/session` see the token as if it never carried them. A project on one issuer changes nothing: its one issuer is the default.

The alternative was to leave it to the routes: `RequireIssuer` on every route that is for one kind of user. That was the position until now, and the template's own routes require no issuer, so with a second issuer configured a token from it that carried `settings:write` changed a tenant's settings. A second issuer is usually a different party's directory, and what it puts in a token is that party's choice. A route that forgets `RequireIssuer` then fails open; a setting that is off unless turned on fails closed. `RequireIssuer` stays, for a route that is for one issuer's users whatever scope they hold.

## Which scopes are elevated

`settings:write`, and nothing else in the template. It is the one scope the dev realm gives through a role rather than to everyone: the `admin` realm role, "Administers the tenant: may change its settings (the settings:write scope)" (`dev/StarterApp.AppHost/Realms/starterapp-realm.json`). It is also the one write that is not owner-scoped: the row belongs to the tenant, so the scope is the only thing between a caller and every other person in the tenant. The other write scopes (`customers:write`, `orders:write`, `products:write`) change only the caller's own rows, and `assistant:use` proposes changes that go through those same routes.

A derived project adds its own administrative scopes to `ElevatedScopes.All`. `TwoIssuerIdentityTests.EveryElevatedScope_IsRequiredByARoute` fails on an entry no route asks for, such as a misspelt one.

## What it does not do

It does not stop the default issuer granting an elevated scope to the wrong person; that is the provider's role assignment. It does not look at the scopes a browser sign-in asks for (`Session:Scope`): an issuer that does not grant `settings:write` may still be asked for it and return it, and the API drops it.

**Re-add trigger:** a project whose elevated access differs by issuer (one issuer may grant one administrative scope and not another); then the setting becomes a list of scopes per issuer. Never back to routes alone.
