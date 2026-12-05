# An image scan failed with "Text file busy" when the image jobs ran at once on runners sharing a home folder

- **Found:** 2026-12-06
- **Who can move it:** an agent, after a CI run of the template and one of a product on its self-hosted runners
- **Waits on:** a CI Build run on `main` of the template; a product's run on its shared self-hosted runners after it merges this

Seen in one product built from this template, on self-hosted runners that are services of one Linux user on one machine: with `docker-build` split into one job per image, the functions image's `Scan the image` step failed 33 ms in with `/home/runner/.local/bin/trivy-bin/trivy: Text file busy` (exit 126) at `entrypoint.sh` line 88 of `aquasecurity/trivy-action`. Another product's three runs with the same matrix passed, so it does not always hit.

The cause is confirmed from the action's source and reproduced locally: the action installs Trivy into `$HOME/.local/bin/trivy-bin` in every job, by cache restore or by install script, and a job that runs it while another job is writing it fails with `Text file busy`, `Permission denied` or `No such file or directory`. The detail, with file and line, is in `docs/decisions/2026-12-06-trivy-installs-in-each-runners-temp-folder.md`.

Made on branch `trivy-shared-binary`: `docker-build` installs Trivy with `aquasecurity/setup-trivy` into `${{ runner.temp }}/trivy`, checks that the `trivy` on `PATH` is that one, and scans with `skip-setup-trivy: true`; `SupplyChainConventionTests.TrivyScans_RunABinaryInstalledInTheRunnersOwnTempFolder` fails on a Trivy scan anywhere under `.github` without that protection. Checked on a Mac on 6 December 2026, not in CI: the workflows parse as YAML (`actionlint` is not installed here and was not run), the build, `dotnet format --verify-no-changes` and the fast filter pass, and the guard failed on five temporary breaks.

What only CI shows:

- On a hosted runner (the template): each `docker-build (<image>)` job logs `Install Trivy` (a cache restore or an install into `/home/runner/work/_temp/trivy/trivy-bin`), `Check the scan runs this runner's Trivy` printing `Version: 0.70.0`, and `Scan the image` running with no `Install Trivy` step of its own inside it, passing as before.
- On self-hosted runners sharing a home folder (a product): the same steps, with each job's path under its own runner's `_work/_temp`, and no `Text file busy` across runs with the three image jobs at once. One run passing proves little, since the race did not always hit before; this entry moves to `done/` after several such runs, or sooner if a run shows the jobs' install steps overlapping in time.
