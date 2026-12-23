# A migration run that creates its database leaves a connection open to the server's own database

- **Found:** 2026-12-23
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-23

In a product built from this template, the whole test suite failed seven unrelated tests in its last ten seconds, three runs out of three, with `53300: sorry, too many clients already`. The connections open on its test server climbed through each run to the limit of 100, and at the end 40 of them were idle on the server's own `postgres` database, each last used for `create database`. The same test added here found one connection left behind after one run.

## What was wrong

`DatabaseMigrationEngine.MigrateDatabase` creates a missing database through DbUp's `EnsureDatabase`, which connects to the server's own database with a pooled connection, and the pool kept it open, idle, after the run. A deployed migrator creates one database and exits, so it never mattered there; migration tests create a scratch database in most tests, in one process, and each left one behind. The script connections were made unpooled on 22 December for the same reason; this one was missed. It is now unpooled too. `MigrationEngineEdgeTests.ARunThatCreatesItsDatabase_LeavesNoConnectionOpenToTheServersOwnDatabase` read 1 where 0 was expected before the change and passes after it.
