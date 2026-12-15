# Every sign-in wrote the remembered issuer back to the tab's storage

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. `signIn` in `web/src/lib/auth.ts` took its issuer from a default parameter that read `sessionStorage`, then wrote whatever it had back to `sessionStorage`. So a sign-in again, a step-up or a sign-in with other scopes stored a value it had just read from there, and CodeQL reports the write as clear-text storage of sensitive data. The value is an issuer's configured name, not a secret, but the write served no purpose. `signIn` now writes only when an issuer is passed as a fresh choice (the sign-in page's buttons) and reads the remembered one otherwise; its callers are unchanged. The test "writes the issuer to the tab only when it is passed as a fresh choice" in `web/src/lib/auth.test.ts` failed before the fix. Whether CodeQL's alert closes is unconfirmed until its next run on main.
