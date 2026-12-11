# The browser tests turned off every certificate check in Node to reach an API on this machine

- **Found:** 2026-12-06
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-11

`web/e2e/lib/fixtures.ts` set `process.env.NODE_TLS_REJECT_UNAUTHORIZED = '0'` when `API_URL` was HTTPS on `localhost` or `127.0.0.1`, so its direct calls to the API (`apiAs`, and `fetch` in `appearance.spec.ts`) would accept the ASP.NET development certificate. The setting is process-wide: from then on the test worker accepted any certificate from any host, Keycloak included. CodeQL reports it as `js/disabling-certificate-validation` (alert #13 here). This repository is public and only records the alert; a private repository made from it fails its weekly CodeQL run on any finding (`2026-12-02-dependabot-on-a-hosted-runner-and-codeql-fails.md`), so its JavaScript analysis was red.

## What was wrong

Node was told to check no certificate rather than to trust the one it needed. The line is gone. `web/playwright.config.ts` now exports the development certificate as PEM (`dotnet dev-certs https --export-path web/e2e-logs/dev-cert.pem --format Pem`, the certificate alone, no key) when `API_URL` is HTTPS on this machine and `NODE_EXTRA_CA_CERTS` is not already set, and sets `NODE_EXTRA_CA_CERTS` to it; the test workers start after the configuration is read and inherit it, so Node trusts exactly that certificate and checks every other. `web/e2e/run-e2e.sh`, which CI runs in both shapes (`E2E_DEPLOYED=1` included), serves its API over plain HTTP, so neither it nor the CI job needs the certificate and neither changed. Checked on 8 December 2026: against a server on `localhost` serving the development certificate over HTTPS, a Node `fetch` without the variable failed with `DEPTH_ZERO_SELF_SIGNED_CERT` and with it answered 200, at `localhost` and at `127.0.0.1`; a throwaway spec run through Playwright with the variable unset by its caller reached the API from its worker. `run-e2e.sh` passed in both shapes. No test checked this before: it is a test harness setting, and the CodeQL query is the check.

Left as they are, because neither is Node trusting a certificate it should not: `web/e2e/screenshots.mjs` gives its browser context `ignoreHTTPSErrors`, which affects only that hand-run screenshot script's browser, and `web/vite.config.ts` proxies `/api` with `secure: false`, which is the dev server reaching the developer's own API. CodeQL does not report either.

**For a product merging this:** the merge removes the line from `fixtures.ts` and brings the export in `playwright.config.ts`. A product that copied `NODE_TLS_REJECT_UNAUTHORIZED = '0'` (or `rejectUnauthorized: false`) into its own specs, fixtures or e2e scripts removes it too; if those call an API on this machine over HTTPS, they run under Playwright, which now sets `NODE_EXTRA_CA_CERTS`, or, run outside it, set `NODE_EXTRA_CA_CERTS` to a PEM from `dotnet dev-certs https --export-path <file> --format Pem` before Node starts (Node reads it only at start), or call the API over plain HTTP as `run-e2e.sh` does.
