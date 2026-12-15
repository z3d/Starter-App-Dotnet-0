# A session whose issuer was no longer configured sent its refresh token to the default issuer

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. `BrowserSessionMiddleware` and the sign-out endpoint resolved a session's issuer with `issuers.Find(session.Issuer) ?? issuers.Default`. After an issuer was taken out of the settings, a session it had signed in was refreshed and revoked at the default issuer, which was sent another provider's refresh token, and sign-out sent the id token to the default issuer's sign-out address. `BrowserSessionEndpoints.IssuerOf` now gives no issuer for a name that is not configured (a session with no name is still the default issuer's). The middleware ends such a session at its next request without calling any provider, and sign-out removes it, skips the revoke and goes to the signed-out page. `TwoIssuerBrowserSessionTests.ASessionWhoseIssuerIsNoLongerConfigured_Ends_AndItsTokensAreSentNowhere` and `SigningOutOfASessionWhoseIssuerIsNoLongerConfigured_RevokesNothing_AndGoesToNoProvider` failed before the fix.
