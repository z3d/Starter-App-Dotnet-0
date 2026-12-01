# Where RUNS_ON is set, Dependabot's pull requests are checked on a hosted runner and any CodeQL finding fails the weekly run

- **Date:** 2026-12-02
- **Decided by:** the owner
- **Status:** Accepted

A private repository sets `RUNS_ON` to run its workflows on the owner's build machine, because hosted minutes are limited there. Until now a run started by Dependabot was skipped on such a repository, and the weekly CodeQL run reported its findings without failing.

**Dependabot.** A run Dependabot started goes to a hosted runner: the build and unit tests, the web checks, the integration tests, the secret scan and the documentation checks. The browser, Aspire and image jobs are not run for it. The alternative was to keep skipping: a skipped job counts as passed, so a dependency bump, a major version included, could merge with nothing run on it and was first tested on `main`, on the build machine. Running a bump's new third-party code on a hosted runner first keeps it off the build machine until it has passed there. Dependabot's updates are weekly and grouped, so the minutes this spends are few. A person who re-runs a Dependabot run is its actor, so that re-run goes to the build machine with every job.

**CodeQL.** A private repository on GitHub Free cannot store code-scanning results, so the analysis runs weekly on the build machine and writes its findings to the job summary and a SARIF artifact. That run now fails when it has any finding. The alternative was a threshold above zero; the owner chose none, so a finding is either fixed or excluded in the CodeQL configuration with its reason.

**Re-add trigger:** the hosted minutes Dependabot's runs spend in a month come near the plan's allowance, or the weekly CodeQL run fails on findings that are not defects often enough that its failures are ignored.
