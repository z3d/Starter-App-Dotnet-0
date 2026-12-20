# Two issuers: taking the change, and adding a second issuer

The API can trust more than one token issuer at once, one per kind of user, such as staff signing in with one provider and customers with another (`docs/decisions/2026-12-12-the-api-trusts-one-issuer-per-kind-of-user.md`). This runbook is for a derived project taking that change by merge.

## A project that stays on one issuer

Nothing changes. The flat settings (`Identity:Authority`, `Identity:MetadataAddress`, `Identity:Audience`, `Identity:RequireHttpsMetadata`, `Identity:ClockSkewSeconds`, `Identity:StepUpAcrValues` and `Identity:Session:*`) are read as one issuer named `default`, validated by the `Bearer` scheme as before. Subjects are stored as they always were, so no row changes and no migration runs. The sign-in URLs are the same, and the web app signs in straight away as before.

To confirm it after the merge:

1. Run the tests. `JwtIdentityIntegrationTests`, `BrowserSessionTests`, `IdentityProviderOutageTests`, `OpenApiSecurityTests` and `RouteRefusalTests` pass unchanged.
2. Start the API with its usual settings. It starts; a settings mistake that would make it trust the wrong issuer stops start-up and names the setting.
3. `GET /api/auth/issuers` answers one entry, `default`, when a session client is configured.
4. A request with the project's usual token answers as before, and `GET /api/auth/session` in the web app shows the same subject as before, now with `issuer` `default`.

## Adding a second issuer

### Decide, per issuer, and record it

These are the owner's decisions, recorded in `docs/decisions/` (the derivation skill's identity-provider question):

- **Its name.** Lower-case letters, digits and hyphens, such as `staff` or `customers`. It appears in `ICurrentUser.Issuer`, in `RequireIssuer`, in the sign-in URL and, for every issuer but the default one, in the stored subject (`customers#<sub>`), so it never changes once rows exist.
- **Which issuer is the default.** Its subjects are stored as they are. A project that already has rows makes its existing issuer the default, so those rows stay its users'.
- **The audience** its access tokens carry for this API.
- **Where the tenant comes from.** A claim (`TenantClaim`, `tid` unless set) or one fixed tenant (`TenantId`) for an issuer whose tokens carry none. Two issuers that give the same tenant id share that tenant's rows; that is how staff see their customers' data. A token without its issuer's tenant is refused with 401.
- **Where its scopes, second factor and roles are.** `ScopeClaims` (`scp` and `scope` unless set), `AuthenticationMethodClaims` (`amr` unless set), `MfaValues` (`mfa` unless set) and `RoleClaims` (`roles` unless set). Read them from a real access token from the provider, for this API, before filling them in.
- **Whether it grants elevated scopes.** `GrantsElevatedScopes` is true for the default issuer and false for every other one unless set. An issuer that does not grant them has the scopes in `ElevatedScopes.All` (`settings:write` in the template) dropped from its tokens when the identity is mapped, so its users cannot change a tenant's settings whatever their token says. Set it to `true` only for an issuer whose administrators are meant to administer here, and add the project's own administrative scopes to `ElevatedScopes.All` (`docs/decisions/2026-12-15-an-elevated-scope-counts-only-from-an-issuer-set-to-grant-it.md`).
- **Whether it grants staff roles.** `GrantsStaffRoles` is true for the default issuer and false for every other one unless set. An issuer that does not grant them has the roles in `StaffRoles.All` (`staff` in the template) dropped from its tokens when the identity is mapped, so a customer directory that also names a role `staff`, or a role a product checks for its staff, does not pass `RequireRole`. Its own roles (a role not in `StaffRoles.All`) pass as they are. Set it to `true` only for an issuer whose people are the project's staff, and put every role the project's staff routes check in `StaffRoles.All` (`docs/decisions/2026-12-21-a-staff-role-counts-only-from-an-issuer-set-to-grant-it.md`).
- **Which routes it may call.** Routes that are for one kind of user only say so with `RequireIssuer`, whatever scopes that user holds.
- **Its browser-session client,** if its users sign in through the web app: client id, secret, scopes, and the audience or organisation the sign-in asks for.

### Change the settings

Move the flat settings into the list; the two shapes together stop start-up. `appsettings.json` ships `Identity:Audience`, so blank it (or delete it) there:

```json
{
  "Identity": {
    "Audience": "",
    "DefaultIssuer": "staff",
    "Issuers": {
      "staff": {
        "DisplayName": "Staff",
        "Authority": "https://login.example.com/tenant-id/v2.0",
        "Audience": "api://starterapp",
        "Session": { "ClientId": "staff-web", "Scope": "openid orders:read orders:write" }
      },
      "customers": {
        "DisplayName": "Customers",
        "Authority": "https://customers.example.com/",
        "Audience": "https://api.example.com",
        "TenantClaim": "org_id",
        "ScopeClaims": [ "scope" ],
        "AuthenticationMethodClaims": [ "acr" ],
        "MfaValues": [ "the provider's multi-factor acr value" ],
        "RoleClaims": [ "https://customers.example.com/roles" ],
        "GrantsElevatedScopes": false,
        "GrantsStaffRoles": false,
        "Session": { "ClientId": "customers-web", "Scope": "openid orders:read" }
      }
    },
    "Session": { "WebOrigin": "https://app.example.com" }
  }
}
```

Secrets (`Identity:Issuers:<name>:Session:ClientSecret`) go in the platform's settings, never in the file. `Issuer` is set only when the provider's tokens carry an `iss` other than `Authority`; `MetadataAddress` only when discovery is fetched over another hostname. `Identity:Session:IdleMinutes`, `MaxHours` and `WebOrigin` stay where they were: they are the session's, not an issuer's. Each issuer's redirect URI is the same, `<WebOrigin>/api/auth/callback`.

### Mark the routes

```csharp
var staff = app.MapGroup("/api/v1/staff").RequireAuthorization().RequireIssuer("staff");
```

Another issuer's valid token gets 403. A name that is not configured stops start-up. Add a route refusal case for the group in the project's own tests, as `RouteRefusalTests.EveryRouteThatRequiresAnIssuer_RefusesAnotherIssuersValidToken_With403_AndAdmitsItsOwn` does for the template.

### Check it

- Every test passes; `IdentitySchemeConventionTests` lists the schemes it found if anything else was registered.
- A token from each issuer is accepted on a route that requires none; each issuer's routes refuse the other's token with 403.
- A token from an issuer that does not grant elevated scopes, carrying `settings:write`, gets 403 `insufficient_scope` on `PUT /api/v1/settings/appearance`, and `GET /api/auth/session` for its users lists no elevated scope.
- A token from an issuer that does not grant staff roles, carrying a role in `StaffRoles.All`, gets 403 `insufficient_scope` on a route that requires that role, and `GET /api/auth/session` for its users lists no staff role; a role of its own that is not in the set is listed and admitted.
- `GET /api/auth/issuers` lists both, and the web app's sign-in offers both by their display names.
- Anything new that keys on a person uses `ICurrentUser.Subject`, never a raw `sub`, or the same `sub` from the two providers becomes one person.

## Taking an issuer out

Remove its entry under `Identity:Issuers`. Its tokens are then refused with 401, and each browser session it signed in ends at its next request: the person sees the session-ended page and signs in with an issuer that is still there. The API sends those sessions' refresh tokens to nobody, so revoke them at the removed provider itself if they must not outlive it. Rows its users own keep their `<name>#<sub>` owner, so never reuse the name for another provider.

Locally, `Identity__SecondRealm=true dotnet run --project dev/StarterApp.AppHost` runs the stack with a second dev realm, `starterapp-customers`, as the second issuer.
