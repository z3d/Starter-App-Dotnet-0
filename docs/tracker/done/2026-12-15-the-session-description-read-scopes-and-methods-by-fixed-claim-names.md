# GET /api/auth/session read scopes and sign-in methods by fixed claim names

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. The endpoint built `scope` from the token's `scope` and `scp` claims and `authenticationMethods` from `amr`, whatever the caller's issuer was set to read (`ScopeClaims`, `AuthenticationMethodClaims`, `MfaValues`). For an issuer that keeps its second factor in `acr`, the web app was told the person had no `mfa` while the API accepted their writes, and a claim the issuer does not map was listed as a scope. The endpoint now reports `ICurrentUser.Scopes` and `ICurrentUser.AuthenticationMethods`, which are what every scope and second-factor check reads, so it also leaves out an elevated scope the issuer does not grant. `TwoIssuerBrowserSessionTests.ASession_IsDescribedThroughItsIssuersClaimMapping_NotByFixedClaimNames` failed before the fix.
