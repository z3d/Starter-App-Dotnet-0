---
name: data-access
description: EF Core mapping, xmin concurrency tokens, DbUp migrations and constraint naming, connection-string resolution. Use when modifying database schema, migrations, or data access code.
user-invocable: false
---

# Data Access

Entity mappings are per-entity `IEntityTypeConfiguration<T>` classes under `src/StarterApp.Application/Data/Configurations/`, discovered by `ApplyConfigurationsFromAssembly()`. Read an existing configuration before adding one.

## The rules

- **Value objects map with `OwnsOne`** and explicit column names; a value object is never a `DbSet` (convention-enforced).
- **Aggregate collections use backing-field access** (`Navigation(...).UsePropertyAccessMode(PropertyAccessMode.Field)`), so the aggregate owns `_items` privately and EF populates via `.Include()`. No public setters on navigation collections.
- **Every aggregate root (`Customer`, `Order`, `Product`) carries an `xmin` row-version token** (`uint RowVersion`, `.IsRowVersion()`). The resulting `DbUpdateConcurrencyException` → 409 mapping is load-bearing — the k6 write-contention scenario exercises it under load. The token is the aggregate's own row, so `DomainEventsInterceptor` writes that row (its `LastUpdated`) whenever a row in one of its child collections is added, changed or removed in the save; a child reached through a collection navigation on the aggregate is covered, one saved without its aggregate loaded is not. A row that is no aggregate but has a concurrency token of its own and child rows is written the same way, and so is the row above it; a child moved from one parent to another writes both. So two saves that each add a child under one loaded parent conflict, whatever the children are: load the parent only where its rule across its children is the point.
- **Enums persist as strings** via `HasConversion<string>()`.
- **Migrations run only through `StarterApp.DbMigrator`** (DbUp, embedded SQL, sequential `0001_...` naming). A script on disk that isn't embedded **silently never runs** — convention-tested. Every run holds a session advisory lock (`DatabaseMigrationEngine.MigrationLockKey`) around the upgrade, so overlapping runs serialize instead of applying the same script twice. From script 0010 a migration is one phase of an expand/contract change and is named `Expand` or `Contract`; `MigrationCompatibilityConventionTests` refuses what the previous build cannot run against. → [reference/migrations.md](reference/migrations.md)
- **A tenant's table carries `tenant_id` and a forced tenant policy from the script that creates it; switching row-level security on for an existing table is a Contract step.** The previous build does not bind a tenant. The migrator's `ApplicationRoleSetup` grants every table to the application roles after each run, so a script never grants; `TenantRowSecurityTests` reads the catalog and fails a tenant table without its forced policy, a table with neither a `tenant_id` nor a listed reason, and a table the roles cannot use. A script's `DO` block uses `$$`, never `$name$`: DbUp reads `$name$` as one of its variables and fails the run. A backfill over a forced table as a non-superuser owner (the deployed migrator) sees no rows unless the script wraps it in `ALTER TABLE ... NO FORCE ROW LEVEL SECURITY` and `FORCE` again.
- **A script that changes rows by what is in a forced table lifts the policy for that change, or binds each tenant in turn.** The migrator owns the tables and is no superuser, so with no tenant bound its `UPDATE` finds no rows and says nothing. `ALTER TABLE t NO FORCE ROW LEVEL SECURITY`, the change, then `FORCE` again in the same script; or a loop over a table that is not forced itself, with `set_config('app.tenant_id', ...)` in it (`ForcedRowPolicyConventionTests`; a script that is right as it is goes in `ForcedRowPolicyExemptions.cs` with the reason).
- **A script runs as an administrator that is not a superuser, so the tests migrate as one.** A managed server's administrator has CREATEDB and CREATEROLE and no more. The integration fixture runs the scripts and the role set-up as such a login (`TestDatabaseFixture.MigratorLogin`; `MigratorLoginTests` holds it), keeping the superuser for creating that login and for the reset between tests. A superuser hides two faults. One is a write to a forced table by its owner, from a trigger or a helper: the owner is held to the policy, so the helper binds the tenant or goes through a named policy, and its test fires it as the application's login, never from a row the superuser seeds, which would pass. The other is a stored custom setting: no function, role or database stores a custom (`app.*`) setting (`CREATE FUNCTION ... SET`, `ALTER FUNCTION`, `ALTER ROLE` or `ALTER DATABASE ... SET`), which on PostgreSQL 15 and later needs a superuser or the SET privilege on that parameter ("permission denied to set parameter"). A helper that needs a setting for its own duration sets it in its body with `set_config(name, value, true)` and restores the old value before every return, with a test that the value does not outlive the helper: a function's stored `SET` clause restores only the parameters it names, and a `set_config(..., true)` on any other parameter inside it lasts to the end of the transaction (seen on PostgreSQL 16.15 and 16.16).
- **Every constraint is explicitly named** — `pk_`, `fk_`, `df_`, `ck_`, `ix_` — *including defaults*. Anonymous constraints get server-generated names a later migration can't drop deterministically. → [reference/migrations.md](reference/migrations.md)
- **Connection resolution differs by design:** the API resolves only `database` and throws if absent (a misconfigured deployment fails loudly); DbMigrator falls back `database` → `postgres` → `DefaultConnection` for standalone runs. The migrator's string is the server administrator's; the API's and the worker's name their own logins, which the migrator creates from `DatabaseLogins:Api` and `DatabaseLogins:Functions`.

## Depth

| Topic | Reference |
|---|---|
| Mapping code shapes, constraint-naming table, migration execution per environment, Aspire wiring | [reference/migrations.md](reference/migrations.md) |

## Related skills

- `ddd-implementation` — the entities being mapped
- `development-workflow` — Aspire and container troubleshooting
