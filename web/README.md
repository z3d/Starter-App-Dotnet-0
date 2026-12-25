# The StarterApp web app

Vite and React, hosted by the AppHost (`dotnet run --project dev/StarterApp.AppHost`, then http://localhost:5173, `dev-user` / `dev-password`). The browser holds no token: the app sends the person to the API's `/api/auth/login`, the API signs them in with the AppHost's dev Keycloak realm and keeps the tokens, and the browser holds an `HttpOnly` session cookie (`docs/DECISIONS.md`, "The browser holds no token"). When the API trusts several issuers, `src/components/sign-in-choice.tsx` asks `GET /api/auth/issuers` and offers each by its display name; with one it signs in straight away, as before. `src/lib/session.tsx` asks `GET /api/auth/session` who is signed in and keeps the session's CSRF token in memory, which `src/lib/api.ts` sends on every change. A 401 on a signed-in session sends them to sign in again, a session the API ended for being idle or too old is signed out at the provider too and lands on `/signed-out`, and a 403 carrying the API's step-up challenge sends them to sign in again with the second factor, each back to the page they were on. The image knows no identity provider.

The API is called only through `src/lib/api.ts`: `call(client.GET('/api/v1/orders/{id}', { params: { path: { id } } }))`. The client is `openapi-fetch` over `src/lib/api.generated.ts`, which `npm run gen:api` writes from the running API's OpenAPI document, so every call is typed by its route: a route that does not exist, a wrong parameter or a wrong body fails to compile, and the response type follows from the route. `call` returns the data typed as what the API sends (`Full`, `src/lib/types.ts`) or throws `ApiError` with the problem details. The generated file is committed; `e2e/run-e2e.sh` regenerates it against the API it boots and, in CI, fails when the committed file differs, so a client that has drifted from the API is caught.

`src/sample/` is the sample page over the Customer/Product/Order sample: it creates each through the API and shows what the API answers, so the identity seam can be seen end to end. A derived project removes it with the sample domain (`docs/DERIVATION-PRUNING.md`) and keeps the shell, the identity helper, the API client, the primitives and the fixtures.

The assistant is off unless the API says it is on (`GET /api/v1/assistant`; `docs/DECISIONS.md`, "The assistant is optional, proposes and never writes"). When it is on, the shell shows a button and a rail item that open the dock (`src/components/assistant-dock.tsx`), and `src/lib/interface.ts` remembers whether the person left it open. `src/lib/assistant.ts` is the browser half of a turn: it sends the conversation to the API, runs the reads the model asks for through `client` as the person, and stops at a question, a table or graph, or one proposal, which `assistant-panel.tsx` shows as a card that sends nothing until it is confirmed. A card's fields come from `GET /api/v1/assistant/routes`, the jobs a person can start from `src/lib/journeys.ts`, and a drawing the model makes passes `src/lib/graphic.ts`, which keeps only shapes and text in the app's palette.

```bash
npm run dev            # the dev server alone, proxying /api to VITE_API_URL (default https://localhost:7286)
npm run typecheck && npm run lint && npm run format:check && npm run build
npm run gen:api        # regenerate src/lib/api.generated.ts from the running API (OPENAPI_URL overrides the default)
```

## Testing

```bash
npm test                                   # unit and component tests (Vitest, jsdom): src/**/*.test.ts(x)
npm run e2e                                # browser tests (Playwright) against the rig on :7286 / :8090 / :5183 (BASE_URL, API_URL, IDP_URL override)
e2e/run-e2e.sh                             # the same tests against a stack the script boots: PostgreSQL, the dev Keycloak, the migrator, the API, the dev server
e2e/run-e2e.sh --grep "sign"               # arguments go to `playwright test`
E2E_DEPLOYED=1 e2e/run-e2e.sh              # the built site served by the API itself, as deployed, and the e2e/deployed project
IDP_WAIT_SECONDS=360 API_WAIT_SECONDS=300 e2e/run-e2e.sh  # wait longer than two minutes each for Keycloak and the API (a busy Docker host)
npx playwright install chromium            # once, for the browser
```

The unit tests cover the HTTP client and the identity helpers (`src/lib/api.ts`, `auth.ts`) with `fetch` and the navigation stood in for, the component vocabulary (`src/components/ui`), the command palette, the image (`src/test/deploy.test.ts` checks it carries no identity provider, the page connects only to its own origin, and the API asks for the scopes the app expects), and three scans of the source: `spelling.test.ts` fails on American spellings in text a person reads, `day-from-utc.test.ts` fails on a calendar day cut from a UTC timestamp, and `fields.test.ts` fails on a page that goes round the shared form, picker, list and confirming button (`docs/decisions/2026-12-25-a-page-answers-where-the-person-is-looking.md`). The browser tests (`e2e/tests`) drive the app against a live API and the dev Keycloak: signing in through the identity provider, the step-up challenge (as `password-only`, whose token carries no second factor; the realm's `amr` attribute stands in for the factor through the admin API), the rail, the palette, every page at phone width (`phone-width.spec.ts`: the Menu drawer, 44 px controls with 16 px field text, nothing scrolling sideways in a 390 by 844 window, and the desktop layout back on widening), and the sample page's product, customer and order with a refusal decided by the token's scopes. The fixtures in `e2e/lib/fixtures.ts` sign a test in through the API over HTTP, filling Keycloak's form and following the redirects back so the browser context holds the session cookie, so only the sign-in specs go through Keycloak's page in a browser; `sign-in.spec.ts` also checks the page cannot read the cookie, no token is stored anywhere, and signing out ends the session at the provider. CI runs both (`web` and `web-e2e` in `.github/workflows/ci.yml`); the browser job boots its stack with `e2e/run-e2e.sh`, then again with `E2E_DEPLOYED=1` against the image, each waiting up to 360 s for Keycloak (`IDP_WAIT_SECONDS`) and, on a self-hosted runner, starting the API and migrator the build job handed over (`E2E_BUILT=1`) instead of building them.

## Recording the walkthrough

`docs/media/starterapp-walkthrough.mp4` is a narrated recording of the sample: sign in, create a product and a customer, place and confirm an order. A derived project replaces the story with its own and re-records it after every milestone (`AGENTS.md`); the video is committed, so the repository always carries the current one.

The narration lines live at the top of `e2e/walkthrough.mjs`, one per scene, and are spoken by Microsoft's Australian neural voices through `edge-tts` (`pip install --upgrade edge-tts`, 7.3 or later: the service refuses an older version with a 403 and the recording comes out silent; it calls the Edge read-aloud service, so it needs the network). `e2e/lib/narration.mjs` synthesises each line before the browser opens, holds every scene at least as long as its line, and mixes the lines onto the video at the moment each scene began (ffmpeg on the path; without it the silent `.webm` stays). `NARRATOR` picks the voice (`en-AU-NatashaNeural` by default, `en-AU-WilliamMultilingualNeural` is the other Australian one); `NARRATOR=none` records silently. When a scene changes, change its line.

```bash
e2e/run-e2e.sh --walkthrough               # boots the stack on its own ports, records, tears down
BASE_URL=http://localhost:5173 node e2e/walkthrough.mjs   # against the running AppHost rig
```

### Presenting it live

The same walkthrough runs as a live demo with `PRESENTER=1`: no voice and no recording, the app in a visible browser on the largest display that is not the main one (`PRESENTER_SCREEN=main` keeps it on the laptop), and a presenter console at http://localhost:4173 showing each scene's line, what comes next and the whole list. Next (Enter or →) runs a scene; Pause (P) stops at the next wait and opens a scratch tab signed in as the same person, and resuming closes it and carries on in the demo's own tab; Auto (A) runs straight through; clicking a scene jumps to it, forward by running the scenes between, back by resetting the database, restarting the API and replaying. The console takes commands only from its own page or a non-browser client, so another page open in the same browser cannot drive it (`e2e/lib/console-gate.mjs`). A failed step leaves the browser where it stopped. `e2e/lib/presenter.mjs` holds it.

The live demo is paced for a room, slower than the video: `DEMO_SPEED` scales the waits between actions (default 2), `DEMO_TYPING` scales typing (default 4) and `DEMO_SLOWMO` waits that many milliseconds before every click and keystroke (Playwright's `slowMo`, default 450). Replaying up to a scene the presenter jumped to runs at full speed, and a run that went back keeps `slowMo` at 0, since it is fixed when the browser launches. `DEMO_SPEED=1 DEMO_TYPING=1 DEMO_SLOWMO=0` is the video's pace; keep `DEMO_SPEED` at 1 or more, since below it the script can outrun the app. The recording reads none of them.

```bash
e2e/run-e2e.sh --present                   # boots the stack, presents, resets the database to go back
PRESENTER=1 BASE_URL=http://localhost:5173 node e2e/walkthrough.mjs   # against the running AppHost rig (no going back)
```

Each scene is a few lines of Playwright, paced with `pause()` so a viewer can follow, and fields filled with `type()`, which moves off the field once it is filled, as a person tabbing on would, so its accent focus ring is not read as an error; use the same `data-testid`s and names the browser tests use, and add a flow to `e2e/tests` first so the story never drives something untested. `e2e/screenshots.mjs` is the still-image companion (`BASE_URL=http://localhost:5173 node e2e/screenshots.mjs` writes every screen in light, dark and mobile to `e2e/shots/`).
