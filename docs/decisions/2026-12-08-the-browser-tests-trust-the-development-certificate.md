# The browser tests trust the development certificate by name, and turn no certificate check off

- **Date:** 2026-12-08
- **Decided by:** the owner
- **Status:** Accepted

When the browser tests call an API on this machine over HTTPS, Node is given the exported ASP.NET development certificate through `NODE_EXTRA_CA_CERTS`, set in `web/playwright.config.ts` before the test workers start. The alternative was to keep `NODE_TLS_REJECT_UNAUTHORIZED = '0'` for local addresses only, or to exclude the CodeQL finding with a reason.

That setting is process-wide: once set, the worker accepted any certificate from any host, not only the local API's, and CodeQL reports it in every repository made from this one, failing a private one's weekly run. Trusting the one certificate costs a `dotnet dev-certs` export, which the .NET SDK the tests already need provides. `run-e2e.sh` and CI serve the API over plain HTTP and need neither.

**Re-add trigger:** None: a test that has to reach a host whose certificate cannot be exported and trusted calls it over plain HTTP on this machine instead.
