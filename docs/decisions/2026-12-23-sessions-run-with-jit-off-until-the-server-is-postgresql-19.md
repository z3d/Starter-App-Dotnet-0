# The application's database sessions run with JIT off until the server is PostgreSQL 19

- **Date:** 2026-12-23
- **Decided by:** the owner
- **Status:** Accepted

The API, the worker and the job recorder open every database session with `-c jit=off` in its startup options (`DatabaseAuthentication.CreateDataSource`). The alternative was to leave PostgreSQL's default, under which JIT compiles any plan whose estimated cost passes `jit_above_cost`.

On PostgreSQL 16, the version this template runs (`PostgresVersion`), JIT is on by default. For the short statements an application sends, compiling costs far more than it saves: a derived product measured a list read at 1.3 to 1.5 seconds with JIT on. The setting goes in the startup options rather than `ALTER ROLE ... SET jit = off`, because PostgreSQL 16 refuses that statement for a login the migrator does not administer.

PostgreSQL 19, released on 19 November 2026, turns JIT off by default because its cost-based trigger proved unreliable ([release notes](https://www.postgresql.org/docs/release/19.0/)). On 19 the setting changes nothing; it is kept so that 16 to 18 behave the same.

**Re-add trigger:** remove the startup option when `PostgresVersion` is 19 or later everywhere the template runs. Revisit it sooner if a connection pooler that refuses the `options` startup parameter is put in front of the server.
