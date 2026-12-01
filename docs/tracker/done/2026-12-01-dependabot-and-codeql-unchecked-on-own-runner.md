# With RUNS_ON set, Dependabot pull requests run no checks and the CodeQL run cannot fail

- **Found:** 2026-12-01
- **Who can move it:** the owner
- **Waits on:** the owner's decision on whether this is intended
- **Done:** 2026-12-02

Seen in `.github/workflows/ci.yml` lines 43, 74 and 234, `.github/workflows/secret-scan.yml` line 22 and `.github/workflows/codeql.yml` lines 28 and 55 to 73. When the repository variable `RUNS_ON` points the jobs at a runner of the owner's, two things follow.

For a pull request from Dependabot, the `build`, `web` and `docker-build` jobs and the secret scan are skipped. The jobs that need `build` skip with it. A skipped job counts as passing for a required check, so a dependency bump, a major version included, can be merged with nothing having run on it, and is first tested on `main`. The condition reads `github.actor`, which is whoever started the run, not who opened the pull request.

CodeQL runs only weekly and by hand, uploads nothing, and writes its findings to the job summary and an artifact. The "Findings" step always succeeds, so a new finding turns nothing red and tells nobody.

Both are confirmed by reading the workflows, and the comments in them show the trade was made on purpose to spare the runner. Whether `RUNS_ON` is set on this repository, and what actually ran on recent Dependabot pull requests, was not checked. It is recorded so the gap is a decision on record and not only a comment in a workflow.

Options: run at least the `web` job and the secret scan for Dependabot on a hosted runner; have the CodeQL step fail above an accepted number of findings; or record in `docs/decisions/` that the gap is accepted.

## What was wrong

The owner decided on 2 December 2026 (`docs/decisions/2026-12-02-dependabot-on-a-hosted-runner-and-codeql-fails.md`). Where `RUNS_ON` is set, a run Dependabot started now goes to a hosted runner instead of being skipped: the build with its unit tests, the web checks, the integration tests, the secret scan and the documentation checks run there, and the browser, Aspire and image jobs are still left out for it. The weekly CodeQL run on a private repository now fails when it has any finding, after it has kept the SARIF.

Checked: the four workflow files parse, and the pre-push gate passed. Not run: a Dependabot pull request or a CodeQL run on a repository with `RUNS_ON` set. This repository is public and has no `RUNS_ON`, so neither path can run here; the first real run is in a private repository that takes this change.
