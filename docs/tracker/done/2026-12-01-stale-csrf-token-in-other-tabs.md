# After a sign-in or step-up in one tab, every write from the other open tabs is refused with 403 until they reload

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

Seen in `src/StarterApp.Application/Infrastructure/Identity/Session/BrowserSessionEndpoints.cs` (the callback, about line 157) and `web/src/lib/api.ts` line 65. Every completed sign-in, a step-up included, creates a new session with a new CSRF token and replaces the cookie. A tab that was already open keeps the old CSRF token in memory, and the browser now sends the new cookie with its requests.

The middleware compares the old token with the new session's and refuses each write with 403. The client's only answer to a 403 is the step-up check, so the person sees the refusal's text on every save until they reload the page. The same stale token makes sign-out report success when it failed (see `2026-12-01-sign-out-claims-success-when-it-failed.md`).

Confirmed by reading the code on both sides. Not reproduced with two tabs, and no unit or browser test opens two.

A likely fix: on a 403 that is not a step-up challenge, ask `/api/auth/session` for the current CSRF token and try the write once more, or tell the person to reload.

## What was wrong

The client's only answer to a 403 was the step-up check, so a tab holding a CSRF token that another tab's sign-in had replaced was refused on every write. The client's fetch (`fetchWithCurrentCsrf` in `web/src/lib/api.ts`) now answers a 403 on a change that is not a step-up challenge by asking `/api/auth/session` for the current CSRF token. When the token differs from the one sent, the change is sent once more with it; a 403 means the first attempt did not land. It is never sent a third time, a read is not touched, and a token that has not changed means the refusal was for something else and is returned as it was. If the session has ended, the tab signs in again as it does on a 401.

Seven tests in `web/src/lib/api.test.ts` under "a change refused with 403" cover this; three of them fail against the old code. The retry updates the CSRF token only: the session the page holds (its scopes and name) is not reloaded, so a tab still shows what it loaded until the next page load. Run: the web app's format check, lint, typecheck and unit tests. Not run: a browser with two tabs, and nothing on the API side changed.
