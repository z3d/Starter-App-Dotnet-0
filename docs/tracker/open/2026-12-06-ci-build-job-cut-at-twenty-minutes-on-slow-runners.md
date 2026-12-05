# The CI build job was cut off at 20 minutes on a slow self-hosted runner while healthy

- **Found:** 2026-12-06
- **Who can move it:** an agent, after a CI run of the template and one of a product on its slow self-hosted runner
- **Waits on:** a CI Build run on `main` of the template; a product's run on its self-hosted runner after it merges this

Seen in three products built from this template, on a self-hosted Linux runner several times slower than GitHub's hosted ones: the build job's restore and build took up to 787 s, its format check up to 697 s and its fast tests up to 287 s, so healthy runs were cancelled at the job's 20 minutes (the table is in `docs/decisions/2026-12-06-ci-build-job-limit-and-format-job.md`). The CI test split of the same day did not change that, since those products' database tests were already out of the fast step.

Made on branch `build-job-limit`: the build job's limit is 30 minutes, the format check is a job of its own (`format`, 25 minutes, no `needs`), the aspire job's limit is 40 minutes, and the fast tests no longer collect coverage. Checked on a Mac on 6 December 2026, not in CI:

- `ci.yml` parses as YAML; `actionlint` is not installed here and was not run.
- The Release build, `dotnet format --verify-no-changes` over the whole solution, and the fast filter passed (1,266 passed and 4 skipped in `StarterApp.Tests`, the new guard among them, 17 passed and 5 skipped in the AppHost project).
- `HookScriptTests.Ci_VerifiesFormattingAsThePrePushGateDoes_InAJobBesideTheBuild` failed on each temporary break of ci.yml: the check back in the build job, in both jobs, given `--include`, narrowed to `format whitespace --folder`, behind `needs: build`, removed, and without its restore.
- Probes against a scratch file: the build fails on IDE0161, IDE0063, IDE0005, IDE0065 and IDE0055 breaks, and passes a missing final newline and out-of-order usings, which only `dotnet format` catches.

What only CI shows:

- On a hosted runner (the template): `build` passes with no Verify formatting step and no coverage upload, in less time than its 168 to 181 s before; `format` runs beside it from the start, logs a restore and no build, and passes; the later jobs still start after `build` alone.
- On a slow self-hosted runner (a product): `build` finishes inside 30 minutes on runs like those that were cut, `format` inside 25 minutes, and `aspire` inside 40; the runner-facts lines show whether `format` and `build` ran on one machine at once. If any job passes its limit divided by 1.28, its row in the decision is sized again from that run.
