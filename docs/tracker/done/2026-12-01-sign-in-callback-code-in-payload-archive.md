# The sign-in callback's authorization code and state are written to the payload archive unmasked

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

Seen in `src/StarterApp.ServiceDefaults/Payloads/PayloadCaptureSink.cs`, `RedactSensitiveQueryStringValues` (line 284). A query-string value is masked only when its parameter name contains one of `PayloadCaptureOptions.DefaultSensitivePropertyNames`, such as `token`, `secret` or `password`. `GET /api/auth/callback?code=...&state=...` carries neither word, so both values are stored with the captured request.

The risk is low: the code is single-use and is redeemed with the client secret and the PKCE verifier. It is still a credential in a durable store that the masking rules were meant to keep out.

Confirmed by reading the masking code and the name list. No captured payload was inspected.

A likely fix: mask the whole query string for the session routes, or add `code` and `state` as names matched exactly.

## What was wrong

The query-string masking matched a parameter name only against the sensitive-name list, by substring, and `code` and `state` are not on it. Adding them to that list was not an option: the same list masks JSON fields by substring, so `code` would have masked every `postcode` and `errorCode`. `RedactSensitiveQueryStringValues` now also masks a parameter named exactly `code`, and a `state` in the same query string, which is the shape of an OAuth authorization response. A `state` with no `code` beside it is kept, so a list filtered by state still shows its filter in the archive. On any other route a parameter named exactly `code` is now masked in the archived query string too; nothing else about that route changes.

`PayloadCaptureTests.CaptureAsync_MasksTheCodeAndStateOfASignInCallback_AndKeepsAStateThatIsOnlyAFilter` failed before the change. No payload captured from a running sign-in was inspected.
