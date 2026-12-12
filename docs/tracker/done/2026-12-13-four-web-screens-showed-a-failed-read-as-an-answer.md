# Four places in the web app showed a failed read as if it were an answer

- **Found:** 2026-12-13
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-13

## What was wrong

Each of these treated a refused or failed request as a normal answer, and each now says the read failed. A component test for each failed before its fix.

- `web/src/components/palette-picker.tsx` showed the default theme as "in use" when the appearance read failed, which a token with the write scope and not the read scope always meets.
- `web/src/lib/sign-in-issuers.ts` answered an empty list for any failure, so `SignInChoice` signed a person in with the default issuer; where staff and customers use different providers, a customer was sent to the staff provider. It now says the ways to sign in could not be loaded, offers a retry and starts no sign-in.
- The record picker in `web/src/components/assistant-form.tsx` showed an empty list when its read failed.
- `web/src/components/assistant-panel.tsx` said an order could not be found for any error on the read; it now says so only for a 404.

The walkthrough recorder had the same fault: `finish` in `web/e2e/lib/narration.mjs` swallowed every ffmpeg failure and could return a partial video. Only a missing ffmpeg now keeps the silent recording.
