# The browser, load and security scripts compiled the API inside the time they gave it to start

- **Found:** 2026-12-02
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

`web/e2e/run-e2e.sh` started the migrator and the API with `dotnet run -c Release` and then gave the API `API_WAIT_SECONDS` (120) to answer. Nothing built them first, and `dotnet run` compiles without printing, so the compile counted against the wait. In a derived project with a much larger solution, the API had not finished compiling on a slow CI runner when the wait ran out: the browser job failed before any spec ran, with an empty API log. The starter's smaller solution passed on margin. `tests/k6/run-perf.sh` had the same shape with its own wait. `dast/run-dast.sh` already built the API before its wait, but only after the containers had started, and ran the migrator with `dotnet run` unbuilt.

## What was wrong

Each script left the compile to `dotnet run`. All three now build the migrator and the API with `dotnet build … -c Release` before any container starts, with the compiler's output shown, and stop with a message naming the project if either build fails; then each `dotnet run` takes `--no-build`. The waits are unchanged. `StackScriptConventionTests.EveryDotnetRun_IsBuiltFirst_AndRunsWithoutBuilding` reads every `.sh` in the repository and fails on a `dotnet run` without `--no-build` or before a `dotnet build` of the same project; on the old scripts it failed six times (two runs in `run-perf.sh`, three in `run-e2e.sh`, one in `run-dast.sh`).

Run on 2 December 2026 on an ARM Mac with `CONTAINER_CLI=podman web/e2e/run-e2e.sh`: both builds printed and passed (1 and 3 seconds, the projects already compiled from the tests), the migrator and the API ran with `--no-build`, the API was ready, and the browser suite passed, 14 specs in 38 seconds, 78 seconds for the whole run. The slow-runner failure itself was not reproduced here. `run-perf.sh` and `run-dast.sh` were not run; their change is the same build lines and flags, checked with `bash -n` and the convention test.
