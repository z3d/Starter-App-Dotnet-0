# A second issuer's token carrying settings:write could change a tenant's settings

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. `RequireIssuer` was defined and used by no route under `src`, so with a second issuer configured every route took either issuer's token, and the scopes in it were believed whichever issuer signed it. A token from the second issuer that carried `settings:write` passed `PUT /api/v1/settings/appearance`. Each issuer now has `GrantsElevatedScopes`, true by default only for the default issuer, and `JwtIdentityMiddleware` drops the scopes in `ElevatedScopes.All` from any other issuer's identity (`docs/decisions/2026-12-15-an-elevated-scope-counts-only-from-an-issuer-set-to-grant-it.md`). `IssuerIdentityMappingTests.AnElevatedScope_IsKeptFromTheDefaultIssuer_AndDroppedFromAnyOtherIssuerThatIsNotSetToGrantIt` and `TwoIssuerIdentityTests.AnElevatedScopeInAnotherIssuersToken_IsRefusedOnTheRouteThatNeedsIt_UnlessThatIssuerIsSetToGrantIt` failed before the fix.
