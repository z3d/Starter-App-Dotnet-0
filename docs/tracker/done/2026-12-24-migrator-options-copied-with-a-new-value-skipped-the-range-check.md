# Migrator options copied with a new value skipped the range check

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found by a second agent's review of the change that range-checks `MigrationSessionOptions` wherever it is built. Seen in a test only; no run was affected.

## What was wrong

The three timeouts were checked in the record's constructor, and a `with` expression does not go through it: `MigrationSessionOptions.Default with { LockTimeout = TimeSpan.Zero }` was accepted, and PostgreSQL reads a zero timeout as no limit. Each of the three values is now checked in its `init` accessor as well, so a value out of range is refused however the options are built.

`MigrationTimeoutSettingTests.OptionsCopiedWithANewValue_AreRangeCheckedToo` failed before the change (no exception was thrown) and passes after it.
