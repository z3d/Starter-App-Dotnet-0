# The package drift check fails on Microsoft.Extensions.Caching.Postgres 1.2.2, one patch behind 1.2.3

- **Found:** 2026-12-12
- **Who can move it:** an agent
- **Waits on:** nothing

`scripts/dependencies/check-package-drift.py`, run on the `session-encryption` branch on 12 December 2026, exited 1 with one line: "Microsoft.Extensions.Caching.Postgres: 1.2.2 is behind 1.2.3". It names no package that branch added (`Azure.Extensions.AspNetCore.DataProtection.Blobs` 1.5.5, `.Keys` 1.6.5, `Azure.Security.KeyVault.Keys` 4.11.0, `Aspire.Hosting.Azure.KeyVault` 17.0.1 all passed), so `origin/main` at `dbb89c1` fails the same way; that was not run separately. The package is the browser session store's (`BrowserSessionStore.CreatePostgresCache`), so the move wants the session tests (`BrowserSessionTableTests`, `BrowserSessionTests`) run on PostgreSQL with it.
