# A failed script outside a transaction was logged with a statement limit it did not run under

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Seen by reading `DatabaseMigrationEngine.MigrateDatabase` beside the same engine in a derived product, which logs the right figure.

## What was wrong

A script outside a transaction (`-- migrator: no-transaction`) runs under a statement timeout of `Migrator:StatementTimeout` plus three times `Migrator:NoTransactionLockTimeout`, cut to the longest PostgreSQL takes. When such a script failed, the error said a statement over `Migrator:StatementTimeout` fails the script: with the defaults it named 15 minutes when the limit was 45. Someone reading the log to decide whether the build timed out would have been working from the wrong figure.

The limit is now worked out once, cut to the longest allowed there, and the same value is set on the session and written in the log; the message says the lock waits are added for a script outside a transaction.

`MigrationEngineEdgeTests.AFailedScriptOutsideATransaction_IsLoggedWithTheStatementLimitItRanUnder` failed both cases before the change (the log said 00:00:02 for a limit of 00:01:02, and 24 days for a limit cut to 24.20:31:23.647). `AFailedScriptInATransaction_IsLoggedWithTheStatementTimeoutAsSet` passed before and after.

A second review found the log could still differ from the session by a fraction of a millisecond: the session is given whole milliseconds and the log printed the time span as set. Both limits are now cut to whole milliseconds once, before they are set and logged. `AFailedScriptInATransaction_IsLoggedWithTheStatementTimeoutAsSet`, given 00:00:01.0009 and 00:00:02.0009, failed before ("Sub-string not found") and passes after.
