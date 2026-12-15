# A deployment on the issuer list with browser sessions started with no key ring

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. The start-up guard for `Identity:Session:KeyRing:BlobUri` and `Identity:Session:KeyRing:KeyVaultKeyUri` ran only when the flat `Identity:Session:ClientId` was set, and `IdentityIssuersValidation` refuses that setting beside `Identity:Issuers`. So a deployment that listed its issuers and gave one a `Session:ClientId` started outside Development and Testing with neither setting, and encrypted its sessions with Data Protection's default key ring, which no replica shares and no restart keeps. `IdentityIssuersValidation` now refuses to start in that case, naming the missing setting. `BrowserSessionKeyRingGuardTests.Deployed_OnTheIssuerList_WithAnIssuerThatKeepsSessions_AndAKeyRingSettingMissing_TheApiRefusesToStart_NamingIt` failed in all four cases before the fix.
