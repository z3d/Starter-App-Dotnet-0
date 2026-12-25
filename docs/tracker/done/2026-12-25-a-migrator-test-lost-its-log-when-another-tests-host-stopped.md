# A migrator test lost the log it was reading when another test's web host stopped

- **Found:** 2026-12-25
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-25

`MigrationEngineEdgeTests.AFailedScriptOutsideATransaction_IsLoggedWithTheStatementLimitItRanUnder` failed once in a derived project's CI, on a machine running other tests beside it. The captured log held the run's first lines and not its last. The same commit had passed the whole suite before it was pushed.

## What was wrong

The migration engine wrote to Serilog's static logger, and the test read it by putting its own in that place. The static logger belongs to the process: a web host sets it when it starts, and `Log.CloseAndFlush()` empties it when the host stops, so any test whose host stopped in the middle of the run silenced it. That this is what happened in that CI run is inferred from the lost lines; the log does not say which host stopped. The engine now writes to `MigratorLog.Current`, the process's logger unless the caller gave that flow its own, and the capture gives it one. `ARunsLog_IsItsOwn_WhenTheProcessesLoggerIsClosedUnderIt` closes the static logger during a run.
