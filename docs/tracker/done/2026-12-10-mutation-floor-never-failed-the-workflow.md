# The mutation workflow stayed green when a project scored under the floor

- **Found:** 2026-12-10
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-10

`.github/workflows/mutation.yml` ran `tests/mutation/run-mutation.sh | tee mutation-summary.txt` in a step with no `shell:`. GitHub runs such a step without `pipefail`, so the step took `tee`'s exit status and passed whatever the script returned.

## What was wrong

The 60% floor (`BREAK_AT`, since f687de7) never failed a run. Seen in a derived product whose scheduled run of 6 December 2026 printed "Below the 60% floor" at 15% and finished green. The step now names `shell: bash`, which GitHub runs with `-eo pipefail`, so the script's exit status is the step's. This repository's own scores (SharedKernel 76%, Domain 66%) clear the floor, so its runs were green for the right reason. A derived product checks two things when it takes this: that its run still passes, and that the script's `FILTER` names the folders where its shared kernel's tests sit, since a filter that misses them scores low for no fault of the tests.
