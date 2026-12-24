# A migrator timeout written as a bare number was read as days

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found in a derived product. `Migrator:LockTimeout`, `Migrator:StatementTimeout` and `Migrator:NoTransactionLockTimeout` are read by `MigrationSessionOptions.From`. Nothing here was seen to go wrong in a run; the two gaps below were confirmed by tests.

## What was wrong

`TimeSpan.Parse` reads a number with no colon as days. `Migrator:LockTimeout=5`, which reads as five seconds to the person who writes it, was accepted as five days, inside the range the migrator allows, so a script waiting on a lock held by traffic would have waited five days where five seconds was meant. A setting must now hold a colon, and the message says so.

The range check (1 millisecond to `int.MaxValue` milliseconds: PostgreSQL reads less as 0, no limit, and refuses more) sat only in the path that reads configuration. `new MigrationSessionOptions(TimeSpan.Zero, ...)` built in code, as a test or a host does, was accepted and ran scripts with no lock timeout. The record's three values are now checked wherever it is built.

`MigrationTimeoutSettingTests` failed five cases before the change: the bare `5` and `15`, and three options built in code with a zero or negative timeout. `MigrationTimeoutLimitTests`, which runs both kinds of script at the longest accepted timeouts, passed before and after.
