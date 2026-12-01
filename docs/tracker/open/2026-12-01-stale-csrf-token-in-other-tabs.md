# After a sign-in or step-up in one tab, every write from the other open tabs is refused with 403 until they reload

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/BrowserSessionEndpoints.cs` (the callback, about line 157) and `web/src/lib/api.ts` line 65. Every completed sign-in, a step-up included, creates a new session with a new CSRF token and replaces the cookie. A tab that was already open keeps the old CSRF token in memory, and the browser now sends the new cookie with its requests.

The middleware compares the old token with the new session's and refuses each write with 403. The client's only answer to a 403 is the step-up check, so the person sees the refusal's text on every save until they reload the page. The same stale token makes sign-out report success when it failed (see `2026-12-01-sign-out-claims-success-when-it-failed.md`).

Confirmed by reading the code on both sides. Not reproduced with two tabs, and no unit or browser test opens two.

A likely fix: on a 403 that is not a step-up challenge, ask `/api/auth/session` for the current CSRF token and try the write once more, or tell the person to reload.
