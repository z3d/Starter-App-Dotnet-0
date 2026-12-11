# Publish output comes from the pinned Aspire CLI, and a test holds the published shape

- **Date:** 2026-12-11
- **Decided by:** delegated to the agent answering the outside review of `c875542`, on 11 December 2026
- **Status:** Accepted

The Aspire CLI is a pinned prerequisite: `.config/dotnet-tools.json` names `aspire.cli` at the version of the `Aspire.Hosting` packages with `rollForward: false`, and the AppHost sets `AspireCliInvocationMode` to `DnxPinned`. Publish output is generated with `dotnet aspire publish --apphost dev/StarterApp.AppHost/StarterApp.AppHost.csproj`, never with `dotnet run` in publish mode. The `web` resource (the Vite dev server) exists only in run mode. `PublishedShapeTests` builds the AppHost in publish mode in process and holds the shape; the CI `aspire` job also runs the real `aspire publish` and checks its output.

Chosen against leaving the CLI unpinned, which still works because the build falls back to the CLI paired with `Aspire.Hosting.AppHost`, and against a golden copy of the generated Bicep.

## What the documentation says

- https://aspire.dev/get-started/aspire-sdk/ (read 11 December 2026): "C# AppHosts require the Aspire CLI bundle, so install the Aspire CLI before you build or run them." "Otherwise, the default Path mode selects a compatible aspire on PATH, then falls back to the Aspire CLI package paired with Aspire.Hosting.AppHost through DNX." "DnxPinned — always invokes the Aspire CLI through dnx, using Aspire.Cli@<version> pinned to the exact Aspire.Cli version paired with Aspire.Hosting.AppHost. Use this when the CLI must match the AppHost package version exactly, ignoring any local tool manifest." "dotnet run hands the AppHost to aspire run, so use it only to run the AppHost locally. To generate deployment artifacts, use aspire publish instead of dotnet run --operation publish."
- https://aspire.dev/get-started/troubleshooting/ : "When the AppHost uses the Aspire CLI bundle, dotnet run hands the AppHost to aspire run, which waits for the dashboard to become ready. Publish mode never starts the dashboard, so the AppHost rejects the request instead of waiting indefinitely."
- https://aspire.dev/get-started/install-cli/ : "The CLI is published to NuGet.org as the Aspire.Cli global tool and works on Windows, macOS, and Linux."
- https://aspire.dev/reference/cli/commands/aspire-publish/ : "The command only generates files."
- https://aspire.dev/deployment/azure/manifest-format/ : "The deployment manifest is a deprecated compatibility format kept for existing Azure Developer CLI (azd) workflows." It is generated, for troubleshooting only, with `aspire do publish-manifest --output-path ./aspire-manifest.json`.
- https://aspire.dev/testing/write-your-first-test/ builds a resource's environment with `ExecutionConfigurationBuilder` and `DistributedApplicationOperation.Publish` "to generate the environment variables that will be published for the resource, including unresolved binding expressions", which `PublishedShapeTests` does.

## What was run on 11 December 2026 (macOS arm64, .NET SDK 10.0.405, Aspire 17.0.1)

- The command `docs/GETTING-STARTED.md` gave, `DEPLOY_ACK_DEV_IDP=true dotnet run --project dev/StarterApp.AppHost -- --publisher manifest --output-path <dir>/manifest.json`, exited 2 with "The AppHost is in publish mode and cannot be started with 'aspire run'. Use 'aspire publish' instead." It still left a manifest in the folder, written by the AppHost before the CLI gave up, and an untracked `dev/StarterApp.AppHost/aspire.config.json` (now ignored). A command that exits 2 is not one to document, whatever it leaves behind.
- `dotnet aspire publish` without `DEPLOY_ACK_DEV_IDP` exited 6 with the AppHost's "Refusing to publish: the deployed Keycloak is the dev realm, ..." and wrote nothing.
- With `DEPLOY_ACK_DEV_IDP=true` it failed in the `validate-build-only-container-references` step: "Build-only container resource(s) 'web' are not consumed by another resource and won't participate in publish or deploy." `AddViteApp` ran in both modes, though the API image already builds and serves the web app. The legacy manifest had carried `web` as a build-only container no deployment used. With `web` made run-mode only, all 11 steps succeeded in about 9 seconds and wrote `main.bicep` and a folder per resource.
- `dotnet aspire do publish-manifest` also succeeded, with the same resources less `web`.

The output matched what `Program.cs` intends: the migrator as `Microsoft.App/jobs` with `triggerType: 'Manual'`, its identity the only PostgreSQL administrator (`migrator-roles-postgres`), and `DatabaseLogins__*__PrincipalId` from the two app identities; `api` and `functions` with password-less connection strings naming their own identities' principals; `api` and `keycloak` external with one `operator` allow rule on `operator-cidr`, `functions` internal; Keycloak built from `Realms/Dockerfile` with the admin password a container app secret; PostgreSQL 16 with `passwordAuth: 'Disabled'`; Azure Managed Redis `Balanced_B0` with `accessKeysAuthentication: 'Disabled'`; no Seq. Two facts the documentation had not said are now in `docs/GETTING-STARTED.md`: the realm's session client secret reaches the API as a plain setting, and the server carries Aspire's `AllowAllAzureIps` firewall rule.

## The CLI on a machine and on CI

With no `aspire` on `PATH`, the AppHost build ran `dnx --yes aspire.cli@17.0.1 -- setup --install-path ~/.aspire` (seen in a build with an empty home folder), which takes `Aspire.Cli` and `Aspire.Cli.<rid>` (168 MB for osx-arm64) from the configured NuGet source and unpacks the dashboard and DCP into `~/.aspire/versions/<version>`, linked as `~/.aspire/bundle`. The build stamps those paths into the AppHost assembly, so tests and runs need no network for them. A CI runner without the bundle therefore needs nuget.org at build time, as it already does for restore; it is not needed at run time. The setup runs only when no bundle is found, and the build then uses whatever `~/.aspire/bundle` points at, of any version: on a machine shared with an AppHost on another Aspire version the two can meet (not seen here; unconfirmed).

`DnxPinned` was chosen over `Dnx` (which follows the tool manifest) because it ties the build to the package version with no other file in the way, and the tool manifest is held to the same version by `HousekeepingConventionTests.AspireCli_IsPinnedAtTheHostingVersion_AndTheAppHostRunsThatVersion`. The tool package is not covered by a lock file; its version is pinned and its source is nuget.org through `NuGet.config`'s source mapping, like every other package.

**Re-add trigger:** an Aspire release that ships the dashboard and orchestrator without the CLI bundle, or one that publishes from `dotnet run` again; or a hosting repository that needs the legacy manifest as its contract, which would make `publish-manifest` the command to document.
