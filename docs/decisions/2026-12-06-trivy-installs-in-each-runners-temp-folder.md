# Each image job installs Trivy in its runner's own temp folder, and the scan skips the action's own set-up

- **Date:** 2026-12-06
- **Decided by:** delegated to the agent that made it, from a brief by the owner
- **Status:** Accepted

`docker-build` became one job per image (dbmigrator, api, functions) earlier the same day. Each job scanned its image with `aquasecurity/trivy-action` v0.36.0 (commit `ed142fd0673e97e23eac54620cfb913e5ce36c25`), which installs Trivy itself. On GitHub's hosted runners every job has its own machine. A product built from this template runs CI on several self-hosted runners that are services of one Linux user on one machine, so the three jobs run at once and share one home folder. In one of its runs the functions image's scan failed 33 ms in, before scanning anything:

`.../aquasecurity/trivy-action/<sha>/entrypoint.sh: line 88: /home/runner/.local/bin/trivy-bin/trivy: Text file busy` (exit 126)

## What the action does, at the pinned commits

Read from GitHub on 6 December 2026.

- **Where it installs.** `trivy-action` `action.yaml` lines 123 to 133: while `skip-setup-trivy` is `'false'`, it calls `aquasecurity/setup-trivy@3fb12ec12f41e471780db15c232d5dd185dcb514` (v0.2.6) with `version`, `cache` and `token` only, never `path`. `setup-trivy` v0.2.6 `action.yaml` lines 10 to 13: `path` defaults to `$HOME/.local/bin`; line 43: the binary folder is `<path>/trivy-bin`. So every job of the same Linux user installs into `$HOME/.local/bin/trivy-bin`, and no input of `trivy-action` changes that.
- **Install or reuse.** `trivy-action` lines 98 to 109: `version` defaults to `v0.70.0`, `cache` to `'true'`, `skip-setup-trivy` to `'false'`. `setup-trivy` lines 53 to 59: with the cache on and a fixed version it restores the folder from the Actions cache (key `trivy-binary-<version>-<os>-<arch>`), which extracts over whatever is there; lines 64 to 87: on a miss it runs Trivy's `contrib/install.sh` into that folder (`install.sh` at Trivy commit `75c4dc0f`, line 69: `install "${srcdir}/trivy" "${BINDIR}/"`) and copies `contrib` beside it; line 92 puts the folder on `PATH`. It never checks whether a working binary is already there: every job writes the folder, by restore or by install, then runs from it.
- **Running it.** `entrypoint.sh` line 5: `TRIVY_CMD` defaults to `trivy`, found on `PATH`; lines 86 to 88 run it. Line 88 is the line in the error.
- **The vulnerability database.** `trivy-action` lines 56 to 59: `cache-dir` defaults to `${{ github.workspace }}/.cache/trivy`; line 248 always sets `TRIVY_CACHE_DIR` to it; lines 140 to 146 restore it from the Actions cache keyed by the date. The ignore files it writes (`trivy_envs.txt`, lines 156 to 160; `./trivyignores`, `entrypoint.sh` line 62) are in the working folder too.
- **Newer releases.** v0.36.0 is the latest `trivy-action` release. Its default branch, 16 commits on, moves the default Trivy to v0.77.0 and `setup-trivy` to v0.3.1 and still passes no `path`. `setup-trivy` v0.3.1 (`81e514348e19b6112ce2a7e3ecbafe19c1e1f567`) keeps the same default folder (its `action.yaml` line 68) and takes a `path` that must be a literal or an expression such as `${{ runner.temp }}/trivy` (lines 10 to 18, 57 to 66). No release fixes the shared folder for a caller who keeps the action's own set-up.

## The race, reproduced

In an Ubuntu 24.04 container on 6 December 2026, with Trivy's own `install.sh` at the pinned commit and Trivy v0.70.0:

- Two runs of `install.sh` at once into one folder, while a third loop ran `trivy --version` from it: scans failed with exit 126, `Permission denied`, in 7 of 8 rounds over two runs (3 to 59 of 118 to 212 runs a round). Both installers exited 0 and the binary left behind worked.
- The cache-restore path (`tar` extracting the `trivy-bin` folder over the shared one, 20 times) while the loop ran: exit 126 `Text file busy`, the error in the product's run, and exit 127 `No such file or directory`.
- The chosen layout: one runner restoring 20 times and two installs at once into `/runners/1/_work/_temp/trivy`, while a second runner's loop ran its own binary under `/runners/2/_work/_temp/trivy`: 649 runs, none failed.

Which path the product's job took (restore or install) is not known; both fail the same way. That the product's runners each have their own work folder is from how the Actions runner lays itself out (`_work` and `_work/_temp` sit under each runner's own folder), not checked on that machine.

## The choice

`docker-build` installs Trivy with `aquasecurity/setup-trivy` v0.3.1, pinned by commit, with `path: ${{ runner.temp }}/trivy`, `version: v0.70.0` (the pinned action's default, so the scanner is the one that ran before) and `cache: true`; a step then fails the job unless `trivy` on `PATH` is `$RUNNER_TEMP/trivy/trivy-bin/trivy`, and prints its version; the scan keeps its inputs (`CRITICAL,HIGH`, `ignore-unfixed`, `exit-code: 1`, no ignore file of its own; Trivy still reads a `.trivyignore` in the working folder if one is added) and adds `skip-setup-trivy: true`. `RUNNER_TEMP` is per runner even when the home folder is shared, and GitHub empties it at the start and end of each job, so the scan runs the binary its own job put there. On a hosted runner it is one more folder on a machine of its own.

Weighed against:

- **Installing once in an earlier step or job that every scan reuses.** The matrix jobs share no step, and on hosted runners a job before them is on another machine, so the binary would not be there. Within one job there is only one scan.
- **An atomic install (download beside, then rename).** The install and the cache restore are inside `setup-trivy`; making them atomic means replacing them with a script of our own that downloads and checks the release, and a shared folder would still let a job of another version, another workflow or another repository of the same user replace the binary between a job's install and its scan.
- **`max-parallel: 1` on self-hosted runners.** It gives back the time the split was made to save, and it protects only this matrix: a nightly scan, another workflow, or another repository whose jobs run as the same user still installs into the same `$HOME/.local/bin/trivy-bin`. Nothing it gives is not given by the per-runner folder.

**The database cache does not race.** It lives in `${{ github.workspace }}/.cache/trivy`, and the workspace is per runner like the temp folder, so jobs that run at once never share it; jobs on one runner run one after another. The three jobs may try to save the same day's cache key at once, which `actions/cache` reports as a warning and does not fail. It is left as it is. With a per-runner path the binary's cache entry is per runner too where runners' folders differ, which costs a download the first time on each.

`SupplyChainConventionTests.TrivyScans_RunABinaryInstalledInTheRunnersOwnTempFolder` reads every workflow and composite action under `.github`: each `trivy-action` step must have `skip-setup-trivy: true` and an earlier `setup-trivy` step in the same job pinned by commit with a `${{ runner.temp }}` path and a fixed version, and any `setup-trivy` step must take that path and version. It failed on each temporary break: `skip-setup-trivy` removed, the install step removed, its path set to `~/.local/bin`, its version set to `latest`, and an unprotected scan added to `publish-images.yml`.

When `trivy-action` is bumped, the `version` here moves with it to the action's new default (or stays deliberately), since the scan no longer takes the action's own.

**Re-add trigger:** `trivy-action` passes a `path` to `setup-trivy`, or installs somewhere per runner or per job by default; then the separate install step can go and the action's own set-up come back with that input set.
