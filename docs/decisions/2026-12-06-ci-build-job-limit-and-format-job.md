# The CI build job gets 30 minutes, the format check runs in a job of its own, and the fast tests stop collecting coverage

- **Date:** 2026-12-06
- **Decided by:** delegated to the agent that made it, from a brief by the owner
- **Status:** Accepted

The build job's limit was 20 minutes. On GitHub's hosted runners the job takes 3 minutes in the template (build 76 to 83 s, Verify formatting 63 to 70 s, Unit tests 20 to 23 s in runs 47420391797, 47525573212 and 47530084011) and 4 to 6 minutes in products built from it. Products built from this template run CI on self-hosted Linux runners that are sometimes several times slower, and there the job was cut off at 20 minutes on healthy runs. Step times from three products' runs on such a runner that were cut at the limit or came close:

| Build | Verify formatting | Fast tests |
|---|---|---|
| 733 s | 398 s | cut after 68 s |
| 611 s | 383 s | 106 s |
| 778 s | 261 s | 102 s |
| 366 s | 697 s | cut after 141 s |
| 614 s | 421 s | cut after 158 s |
| 787 s | cut after 397 s | not started |

Finished runs there spent 125 to 287 s in the fast tests. The CI test split of the same day (`2026-12-06-ci-splits-tests-by-trait-and-hands-the-build-over.md`) took the database tests out of the fast step, but in most products they were already out of it, so it did not bring the job inside 20 minutes. A job limit is there to stop a hung job, not to fail a healthy one on a slow machine.

**The sizing.** The same rule as `docs/runbooks/ci-test-split.md`: about 2 minutes of setup, plus 1.28 times the measured work, on the slowest runner seen, kept inside the limit. Here the work is measured on the slow runner itself, so no factor is applied to it. Where only hosted times exist, the slow runner's factor is taken as 5: products' build jobs ran 4 to 6 minutes hosted and would have run about 20 to 25 minutes there (the step times above, with the fast tests at their 287 s worst). That factor is an estimate from whole jobs, not from the same steps on the same commit.

| Job | Worst measured or estimated work | Setup + 1.28 × work | Limit |
|---|---|---|---|
| build | build 787 s + fast tests 287 s = 1,074 s | 120 + 1,375 = 1,495 s, 25 min | **30** (was 20) |
| format | restore 150 s (not measured: the hosted logs time the restore and build as one step; 30 s × 5 assumed) + format 697 s = 847 s | 120 + 1,084 = 1,204 s, 20 min | **25** (new) |
| aspire | reached its boot within about 16 min, then the 12-minute boot deadline; a healthy run adds about 14 min of tests (169 s hosted × 5) | 1.28 × 16 + 12 = 32.5 min to report a stuck boot; 1.28 × 16 + 14 = 34.5 min healthy | **40** (was 30) |
| web-e2e | 258 s hosted × 5 = 1,290 s | 120 + 1,651 = 1,771 s, 29.5 min | 35, unchanged |
| integration (all) | 104 s hosted × 5 = 520 s, on a taken build | 120 + 666 = 786 s, 13 min | 25, unchanged |
| docker-build (per image) | 65 s hosted × 5 = 325 s | 120 + 416 = 536 s, 9 min | 20, unchanged |
| web | 44 s hosted × 5 = 220 s | 120 + 282 = 402 s, 7 min | 20, unchanged |

The build's worst build and worst fast-test times came from different runs, so adding them is already pessimistic, and the fast tests' 287 s was measured with coverage on (see below), so it now has room in it too. The aspire row comes from a product's aspire job that printed nothing for the last 14 of its 30 minutes before the limit cancelled it (the hang that led to the 12-minute boot deadline): it reached its boot within about 16 minutes, so at 30 the deadline's report of every resource's state would arrive about 2 minutes before the cancel, and 1.28 times that lead-in no longer fits. The web-e2e row's only slow-runner evidence is that a product's browser job passed inside 35 minutes with Keycloak's 360 s wait; integration and web-e2e assume the build is handed over on the same machine, as the runbook says. A job that builds for itself on a slow runner adds up to 13 minutes and needs more.

**The format check runs in its own job.** It was a step of the build job, after the build, so its 4 to 12 minutes on the slow runner were added to the build's, and the build's result waited on it. Three ways were weighed:

- **Leave it.** The build job would need about 120 + 1.28 × (787 + 697 + 287) = 2,387 s, 40 minutes, and a slow format would still decide whether the build passed.
- **Run it only where nothing else checks.** The pre-push gate (`.githooks/pre-push`) runs the same `dotnet format --verify-no-changes` over the whole solution, and the pre-commit hook checks only whitespace. But CI is the only check on a change that never went through the pre-push gate: a pull request from a fork or from Dependabot, an edit made on GitHub, a push from a clone whose hooks are not yet set (`core.hooksPath` is set by the first build). Nor does the build cover the check by itself: with `EnforceCodeStyleInBuild` and warnings as errors, the Release build failed on a block-scoped namespace (IDE0161), a non-simple using (IDE0063), an unused using (IDE0005), a using inside a namespace (IDE0065), a bad indent, trailing whitespace and a brace on the same line (IDE0055), but it passed a file missing its final newline and a file with its usings out of order; `dotnet format --verify-no-changes` failed both (the second as `IMPORTS`). Those probes were run on 6 December 2026 against a scratch file in the domain project.
- **A job of its own beside the build** (chosen). `format` checks out, restores (`.github/actions/dotnet-build` with `build: 'false'`) and runs the pre-push gate's command, with no `needs`, so it starts with the build and neither waits on nor is skipped by the other. The guarantee is the same command on the same tree; the build passes or fails on its own work.

What it costs: one more job per run, which waits for a runner where a product has few, and which runs at the same time as the build on the same machine (the slow-runner times above were already taken beside the web and image jobs); one more restore, quick where the runner keeps its NuGet folder; a second workspace load of the solution, which the build job no longer does; and a new check, `format`, that a branch protection rule must name or an unformatted pull request can merge with the build green. `HookScriptTests.Ci_VerifiesFormattingAsThePrePushGateDoes_InAJobBesideTheBuild` fails if ci.yml runs the check in the build job, in two jobs or none, behind a `needs`, without a restore, or with any command other than the pre-push gate's.

**The fast tests stop collecting coverage.** The step ran with `--collect:"XPlat Code Coverage"` and uploaded the Cobertura file as an artifact; nothing reads it (no threshold, no report, no step or document names it). On a Mac on 6 December 2026, with another session's gate loading the machine, the fast step took 56 and 58 s with coverage and 30 and 34 s without, the same 1,269 + 22 tests passing, so instrumentation was about 40 per cent of the step. Nothing else in the build job was found to repeat work: the restore runs once (the format step had `--no-restore`, and builds nothing), the hand-over copies in seconds, and the runner facts print a few lines.

**Re-add trigger:** any job's time on the slowest runner a product uses passes its limit divided by 1.28 (build 23 min, format 19.5, aspire 31, web-e2e 27, integration 19.5, docker-build and web 15.5): then size it again from that run's steps. Put the format step back in the build job only if the build job no longer runs where a slow format can push it past its limit. Collect coverage again when something reads it, in a job off the build's limit.
