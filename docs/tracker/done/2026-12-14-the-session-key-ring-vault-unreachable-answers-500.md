# The session key ring's vault unreachable answers 500 to every request with a session cookie

- **Found:** 2026-12-14
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-21

Found in a derived product's removal pass on 14 December 2026 and recorded there under this name; `BrowserSessionStore` came from the template, so the fix is the template's, approved by the owner on 21 December 2026. When the vault that wraps the session key ring cannot be reached, a replica that loads the ring cannot unwrap its keys: `BrowserSessionStore` kept the entry and rethrew Data Protection's `CryptographicException`, which `ResolveExceptionStatusCode` maps to the 500 default, so every request that carried a session cookie answered 500. An outage of the identity provider answers 503.

## What was wrong

A dependency's outage reached the caller as a server bug. The store now throws `BrowserSessionKeyRingUnavailableException` when an entry's key is in the ring but cannot be used, and when the ring cannot protect a new entry, logging one Error with no secret; `ResolveExceptionStatusCode` maps it to 503 and `AddApiProblemDetails` adds `Retry-After: 30` and a detail that names no cause. The entry and the cookie are kept as before, and the start-up guard is unchanged. Why 503: `docs/decisions/2026-12-21-an-unusable-session-key-ring-answers-503.md`.

Tests that failed before the change: `BrowserSessionTests.WhileTheKeyRingsVaultCannotBeReached_ARequestWithASession_Answers503WithRetryAfter_AndTheSessionIsKept` (500 before; through the API with a stand-in vault, it checks the status, the header, the problem body and the log line hold no token, cookie or client secret, and that the session is served once the vault is back), `BrowserSessionKeyRingTests.WhileTheVaultCannotBeReached_ANewSessionCannotBeSaved_AndSavesOnceItIsBack`, `ExceptionStatusCodeMappingTests.ResolveExceptionStatusCode_WithTheSessionKeyRingUnavailable_ShouldReturnServiceUnavailable` and `ProblemDetailsCustomizationTests.AddApiProblemDetails_WithTheSessionKeyRingUnavailable_AsksTheCallerToRetry_AndSaysNothingOfTheCause`. `BrowserSessionKeyRingTests.WhileTheVaultCannotBeReached_ALiveSessionIsKept_AndServedOnceItIsBack` asserted the old `CryptographicException` and was rewritten to assert the new exception; the stand-in vault it used moved to its own file so the API test can use it.
