# Sign-out hid a revocation the provider refused, and a failed lookup of the provider's sign-out address

- **Found:** 2026-12-13
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-13

## What was wrong

`IdentityProviderClient.RevokeAsync` did not read the provider's answer, so a revocation answered with 400 or 503 left the refresh token live with nothing thrown and nothing logged. It now fails on an answer that is not a success, and the callers' existing catch logs the warning. In `BrowserSessionEndpoints` an empty catch sent the person to the local signed-out page when the provider's addresses could not be read, leaving the provider's own session open with no log line; it now logs a warning. The person is signed out of the application in both cases, as before. `BrowserSessionTests.SignOut_WhenTheProviderRefusesTheRevocation_StillSignsOut_AndSaysTheTokenWasNotRevoked` and `SignOut_WhenTheProvidersAddressesCannotBeRead_SignsOutHere_AndSaysTheProvidersSessionWasLeftOpen` failed before the fix.
