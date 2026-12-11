# npm installs run no scripts, CI checks each package's signature, and a routine web bump waits a week

- **Date:** 2026-12-11
- **Decided by:** the owner
- **Status:** Accepted

Three guards on the web app's packages:

1. `web/.npmrc` sets `ignore-scripts=true`, so no package runs a script when it is installed. The API image's build copies the file, so the same holds there.
2. CI runs `npm audit signatures` after `npm ci`, which fails when a package is not the one its publisher signed.
3. Dependabot's npm updates carry a seven-day cooldown, so a routine bump is proposed only once the version is a week old.

Chosen against npm's own minimum release age in `.npmrc`. That setting holds back every new version, a security fix included, so the week it protects against a hijacked release is also a week without a fix. Dependabot's cooldown applies to version updates only; its security updates are opened at once.

Why. A script that runs on install is the usual way a bad package does its harm, and a hijacked release is usually found and withdrawn within days. On 11 December 2026 one package in the lock file declared an install script (`fsevents`, optional, macOS only, with a prebuilt binary), and a clean `npm ci` with scripts off still type-checked, tested and built. The Playwright browser is installed by its own command, not by a script.

A package that needs its script gets it by name, in the step that needs it (`npm rebuild <package> --ignore-scripts=false`), with the reason beside it. `ignore-scripts` also stops `pre` and `post` scripts in `web/package.json`; it has none, and one is not added.

`SupplyChainConventionTests` holds the three settings.

**Re-add trigger:** a package the web app needs that cannot work without its install script and has no named-rebuild route; or signature checks failing for a registry outage often enough to block merges.
