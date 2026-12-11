# The AppHost and its tests restore from committed lock files, like every other project

- **Date:** 2026-12-11
- **Decided by:** delegated to the agent answering the outside review of `c875542`, on 11 December 2026
- **Status:** Accepted
- **Replaces:** docs/DECISIONS.md "AppHost projects are exempt from lock files"

`dev/StarterApp.AppHost` and `tests/StarterApp.AppHost.Tests` no longer set `RestorePackagesWithLockFile=false`. Each commits a `packages.lock.json`, and locked-mode restore, the default everywhere, covers them as it covers the other eight projects. Chosen against keeping the exemption with its reason corrected.

Why. The exemption existed because `Aspire.AppHost.Sdk` added the dashboard and orchestrator as direct packages for the host's runtime (`Aspire.Dashboard.Sdk.<rid>`, `Aspire.Hosting.Orchestration.<rid>`), so a lock file written on a Mac named `osx-arm64` and failed on Linux CI. The AppHost left that SDK with the move to Aspire 17.0.1 (`2026-12-11-the-apphost-is-a-plain-sdk-project-on-aspire-17.md`), and the `Aspire.Hosting.AppHost` 17.0.1 package adds no package reference of its own: its build targets take the dashboard and DCP from the Aspire CLI bundle in `~/.aspire` instead (`2026-12-11-publish-with-the-aspire-cli.md`). What was tested on 11 December 2026:

- `dotnet restore --force-evaluate` of both projects on macOS arm64 (SDK 10.0.405) wrote lock files whose only target is `net10.0`, with no runtime-specific target (`net10.0/<rid>`) and no package whose name carries a runtime identifier.
- A locked restore of `tests/StarterApp.AppHost.Tests` (which restores the AppHost and the projects it references) with those lock files passed on linux-x64, in the repository's pinned SDK image `mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e563...` run as `linux/amd64` under Podman. A Windows restore was not run.
- The locked restore and build of the whole solution passed on macOS afterwards.

`HousekeepingConventionTests.EveryProject_RestoresFromALockFile_ThatNamesNoRuntime` fails on a project without a lock file, on any `RestorePackagesWithLockFile` setting in a project file, and on a lock file with a runtime-specific target.

**Re-add trigger:** a lock file of either AppHost project that names a runtime identifier, or a locked restore of it that passes on one platform and fails on another. Then the exemption comes back with that evidence, in a new decision.
