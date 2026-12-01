# With RUNS_ON set, Dependabot pull requests run no checks and the CodeQL run cannot fail

- **Found:** 2026-12-01
- **Who can move it:** the owner
- **Waits on:** the owner's decision on whether this is intended

Seen in `.github/workflows/ci.yml` lines 43, 74 and 234, `.github/workflows/secret-scan.yml` line 22 and `.github/workflows/codeql.yml` lines 28 and 55 to 73. When the repository variable `RUNS_ON` points the jobs at a runner of the owner's, two things follow.

For a pull request from Dependabot, the `build`, `web` and `docker-build` jobs and the secret scan are skipped. The jobs that need `build` skip with it. A skipped job counts as passing for a required check, so a dependency bump, a major version included, can be merged with nothing having run on it, and is first tested on `main`. The condition reads `github.actor`, which is whoever started the run, not who opened the pull request.

CodeQL runs only weekly and by hand, uploads nothing, and writes its findings to the job summary and an artifact. The "Findings" step always succeeds, so a new finding turns nothing red and tells nobody.

Both are confirmed by reading the workflows, and the comments in them show the trade was made on purpose to spare the runner. Whether `RUNS_ON` is set on this repository, and what actually ran on recent Dependabot pull requests, was not checked. It is recorded so the gap is a decision on record and not only a comment in a workflow.

Options: run at least the `web` job and the secret scan for Dependabot on a hosted runner; have the CodeQL step fail above an accepted number of findings; or record in `docs/decisions/` that the gap is accepted.
