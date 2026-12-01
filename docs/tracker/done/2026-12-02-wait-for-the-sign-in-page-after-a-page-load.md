# A browser test that loads a page and waits for the sign-in page with waitForURL failed once in a derived project

- **Found:** 2026-12-02
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

Seen in a derived project's CI on 2 December 2026. A new spec did `page.goto(...)` on a page that needs a sign-in and then `page.waitForURL(/openid-connect\/auth/)`; the wait failed with `net::ERR_ABORTED; maybe frame was detached?`, on the test's first run on that machine and again on its retry. The same spec passed on another machine before and after, and the cause was not reproduced. The reading, unconfirmed: the app leaves for the sign-in as the page loads, and `waitForURL` fails when the navigation it is following is replaced by another.

The starter's own specs with the same shape (`sign-in.spec.ts`, `deployed.spec.ts`) have not failed this way.

## What was wrong

Nothing was shown to be wrong here. The six waits that follow a `page.goto` in `sign-in.spec.ts` and `deployed.spec.ts` now poll the address with `expect(page).toHaveURL(...)`, which asserts the same thing and does not depend on which navigation it catches. The derived project's spec passed on the machine it had failed on once it did the same, which is one failure and one pass, not proof. The waits that follow a click are left as they were. Run: the browser suite on a Mac with the change.
