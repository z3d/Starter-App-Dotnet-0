# The migration tests left their scratch databases on the test server

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Seen while carrying migration tests over from a derived product, whose tests drop theirs. Every migration test that needs a database of its own made one named `migration_<random>` (one test, `migrator_login_<random>`) on the shared test container and never dropped it.

## What was wrong

Nothing dropped them. The container is thrown away at the end of a run, so nothing outlived it, but within a run the server carried a database for every migration test that had run, each a copy of the template database on the container's disk, and each one more row for the tests that read `pg_database` or `pg_stat_activity` to step over.

`ScratchDatabases` now hands out the databases and drops the ones it made when the test ends, with `DROP DATABASE ... WITH (FORCE)`, which ends any session still connected first. The eight migration test classes take their databases from it and dispose it after each test; `MigratorTestSupport.ScratchDatabase` is gone, so there is no other way to get one.

`TestDatabaseFixture.DisposeAsync` now looks for any `migration_` database before it stops the container and throws, naming them, if one is left. xUnit reports that as a test collection cleanup failure and `dotnet test` exits 1. With the check in place and the classes not yet moved, a run of `MigrationRenameTests` passed its 8 tests and exited 1 with "The run left 1 scratch database(s) on the server"; at normal verbosity only the failure's first line shows, and the text shows at detailed verbosity. With the classes moved the migration tests exit 0. `MigrationScratchDatabasesTests` holds the drop itself, with a connection still open to the database.

A second review found three weak spots in the cleanup itself, fixed without a failing test because each needs a server fault to show: the fixture looked for left-over databases outside its `try`, so a server it could not reach would have left the container running; one database that could not be dropped stopped the rest from being dropped; and `MigrationScratchDatabasesTests` would have leaked its own database had an assertion failed before its dispose.
