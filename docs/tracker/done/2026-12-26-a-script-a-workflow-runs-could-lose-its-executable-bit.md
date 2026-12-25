# A script a workflow runs could lose its executable bit, and nothing noticed

- **Found:** 2026-12-26
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-26

Found in three derived products: the nightly security scan in two of them, and the nightly performance test in the third, ended every run with "Permission denied" (exit 126). The scripts are executable here.

## What was wrong

`dast/run-dast.sh` or `tests/k6/run-perf.sh` was recorded in git as 100644 in those products, where the template has 100755. `dast.yml` and `perf.yml` run them by path, so the step ended before the script's first line and nothing was scanned or measured. The push gate does not run either script, and the workflows run only at night, so every push stayed green.

`ScriptModeConventionTests` now reads each `run:` step under `.github/`, takes the scripts it starts by path, and fails when git does not record one as executable. It holds the files in `.githooks/` to the same rule, since git skips a hook that is not executable. It does not follow a script that another script starts, or a path written from a step's `working-directory`.
