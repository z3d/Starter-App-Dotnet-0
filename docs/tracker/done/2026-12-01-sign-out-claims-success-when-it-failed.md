# The web app says "You are signed out" when the sign-out call failed and the session is still live

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

Seen in `web/src/lib/auth.ts`, `signOut` (lines 71 to 92), in a review of the browser-session change. When `POST /api/auth/logout` answers anything but success, or the call throws, the code still goes to `/signed-out`. The session cookie is `HttpOnly`, so the page cannot remove it, and the server has neither deleted it nor ended the session. Opening the app again shows the person signed in.

A routine way to reach it: a sign-in or a step-up in a second tab gives the session a new CSRF token (see `2026-12-01-stale-csrf-token-in-other-tabs.md`). The first tab still holds the old one, so its sign-out is refused with 403 and it shows the signed-out page. On a shared machine the person walks away from a live session.

Confirmed by reading the code. The unit test "still leaves when the API cannot be reached" asserts the present behaviour. Not reproduced in a browser.

A likely fix: on a failed logout, load the session once to pick up the current CSRF token and try again; if it still fails, say that sign-out did not complete and offer a retry.

## What was wrong

`signOut` went to `/signed-out` whatever the API answered. It now ends the session in steps (`endSession` in `web/src/lib/auth.ts`): when the first `POST /api/auth/logout` is refused or throws, it asks `/api/auth/session` for the current CSRF token and tries once more. A session the API says has already ended counts as signed out. If the second try is refused, the session cannot be read, or the API cannot be reached, the page goes to `/signed-out?reason=sign-out-failed`, which says sign-out did not complete and that the person is still signed in, with a button that tries again; the CSRF token is kept so the retry can use it.

The unit test "still leaves when the API cannot be reached" asserted the old behaviour and is replaced. Five tests in `web/src/lib/auth.test.ts` cover the retry with the new token, a second refusal, an already ended session, an unreachable API and an unreadable session; four of them fail against the old code. Run: the web app's format check, lint, typecheck and unit tests. Not run: a browser, so the new message on `/signed-out` has no test and was not seen on screen, and the Playwright specs, which assert only the successful sign-out and did not need changing.
