# The sign-in callback's authorization code and state are written to the payload archive unmasked

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `src/StarterApp.ServiceDefaults/Payloads/PayloadCaptureSink.cs`, `RedactSensitiveQueryStringValues` (line 284). A query-string value is masked only when its parameter name contains one of `PayloadCaptureOptions.DefaultSensitivePropertyNames`, such as `token`, `secret` or `password`. `GET /api/auth/callback?code=...&state=...` carries neither word, so both values are stored with the captured request.

The risk is low: the code is single-use and is redeemed with the client secret and the PKCE verifier. It is still a credential in a durable store that the masking rules were meant to keep out.

Confirmed by reading the masking code and the name list. No captured payload was inspected.

A likely fix: mask the whole query string for the session routes, or add `code` and `state` as names matched exactly.
