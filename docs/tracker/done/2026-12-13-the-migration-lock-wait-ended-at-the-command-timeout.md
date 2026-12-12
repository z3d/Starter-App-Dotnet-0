# A migrator waiting for another run's lock failed after thirty seconds

- **Found:** 2026-12-13
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-13

## What was wrong

`DatabaseMigrationEngine` takes `pg_advisory_lock` so that a second run (a retried deploy job) waits for the first. The command ran with Npgsql's default command timeout of thirty seconds, so a second run that met a first run inside a long script failed and exited with an error instead of waiting, while a script may run for up to fifteen minutes. The lock command now has no timeout. `MigrationLockTests.Migrate_WhenAnotherRunHoldsTheLockLongerThanTheCommandTimeout_StillWaits` failed before the fix, run with a one-second command timeout and a lock held for two seconds.
