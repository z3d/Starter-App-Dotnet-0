# EF Mapping, Migrations, and Aspire Wiring

## Contents

- Mapping shapes
- Constraint naming
- Migration execution per environment
- Connection-string resolution
- Aspire wiring

## Mapping shapes

Value-object embedding with `OwnsOne` and explicit column names:

```csharp
modelBuilder.Entity<Product>()
    .OwnsOne(p => p.Price, priceBuilder => {
        priceBuilder.Property(m => m.Amount).HasColumnName("price_amount");
        priceBuilder.Property(m => m.Currency).HasColumnName("price_currency");
    });

modelBuilder.Entity<Customer>()
    .OwnsOne(c => c.Email, emailBuilder => {
        emailBuilder.Property(e => e.Value).HasColumnName("email");
    });
```

Aggregate navigation with backing-field access — the root owns the collection privately, EF populates it via `.Include()`, and items added through `Order.AddItem()` get their FK set on save:

```csharp
modelBuilder.Entity<Order>(orderBuilder => {
    orderBuilder.HasMany(o => o.Items)
        .WithOne()
        .HasForeignKey(oi => oi.OrderId)
        .OnDelete(DeleteBehavior.Cascade);
    orderBuilder.Navigation(o => o.Items)
        .UsePropertyAccessMode(PropertyAccessMode.Field);
});
```

Optimistic concurrency via the PostgreSQL `xmin` system column:

```csharp
builder.Property(o => o.RowVersion)
    .HasColumnName("xmin")
    .IsRowVersion();
```

`Order` and `Product` carry this because their stale writes corrupt state or inventory. The API maps the resulting `DbUpdateConcurrencyException` to 409.

## Constraint naming

Every constraint gets an explicit name, enforced by convention test from the first migration onward. Anonymous constraints get system-generated names that later migrations can only discover with fragile dynamic SQL.

| Prefix | Type | Example |
|--------|------|---------|
| `pk_` | Primary key | `CONSTRAINT pk_orders PRIMARY KEY (id)` |
| `fk_` | Foreign key | `CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers(id)` |
| `df_` | Default | `CONSTRAINT df_orders_status DEFAULT 'Pending'` |
| `ck_` | Check | `CONSTRAINT ck_products_stock_non_negative CHECK (stock >= 0)` |
| `ix_` | Index | `CREATE INDEX ix_orders_order_date ON orders (order_date DESC)` |

In `ALTER TABLE`, use the `ADD CONSTRAINT` form:

```sql
ALTER TABLE orders ADD CONSTRAINT ck_orders_status
    CHECK (status IN ('Pending', 'Confirmed', 'Processing', 'Shipped', 'Delivered', 'Cancelled'));
```

The default (`df_`) case is the one that bites: an unnamed `DEFAULT` looks harmless in the creating migration and is undroppable-by-name in the one that changes it.

## Migration execution per environment

Migrations run exclusively through the DbMigrator console app — never in API startup, which races across replicas.

- **Aspire:** AppHost runs DbMigrator with `WaitFor` on PostgreSQL.
- **Container deployments:** run the DbMigrator image/job to completion before rolling out the new API revision; until it has run, that revision's `/health/readiness` reports the database behind (`DatabaseSchemaHealthCheck`).
- **Transactions:** each script runs in its own transaction under `Migrator:LockTimeout` (5s) and `Migrator:StatementTimeout` (15min). A script whose first line is `-- migrator: no-transaction` runs outside one and holds exactly one statement, for `CREATE INDEX CONCURRENTLY` (`MigrationCompatibilityConventionTests`); it waits for locks up to `Migrator:NoTransactionLockTimeout` (10min), because a concurrent build waits for every older transaction in the database. Each of the three is written with colons (`00:00:05`), from 1 millisecond to `24.20:31:23.647`: a bare `5` would be five days and is refused, and so is a value out of range in options built in code.
- **Before any script runs** the migrator, holding the migration lock and after making the renames listed in `RenamedScripts` in the journal (all of them in one transaction, and kept even when the run then stops: a migrator built before the rename must not run against that database again, because it would run the script under its old name), refuses a database with an INVALID index (a concurrent build that failed part-way: drop it by hand as the migrator's login, since no script runs while it is there, and migrate again, and its script builds it; one another session is still building is named as such: wait and migrate again) and a journal that records a script under a number the build gives another script it has not run (a database that ran a branch's script before the branch renumbered it: remove the local container's volume, or list a deliberate rename in `RenamedScripts`). An entry in `RenamedScripts` gives a script's old name and the name it has in this build, both as file names or both as whole journal names; a list this build cannot apply (a new name no script has, an old name a script still has, so a swap or a chain, or an old name listed twice) stops the run before it connects, and `RenamedScriptsTests` fails on it first. A run waiting for the lock polls `pg_try_advisory_lock`, so it holds no snapshot that a concurrent build in the other run would wait for.
- **Standalone dev:** `dotnet run --project src/StarterApp.DbMigrator`.
- **Integration tests:** `TestFixture.RunDbUpMigrations()`.

Scripts are embedded resources in the DbMigrator project with sequential names (`0001_CreateTables.sql`, `0002_AddIndexes.sql`). A convention test verifies every `src/StarterApp.DbMigrator/Scripts/*.sql` file on disk is embedded in the built assembly — an unembedded script silently never runs.

The migrator runs before the new build starts, so the previous build serves against the new schema until the rollout ends. From script 0010 a migration is therefore one phase of an expand/contract change, and its name says which (`MigrationCompatibilityConventionTests`):

- `NNNN_Expand_Name.sql` adds. It may not `DROP` a table, column, view or schema, `RENAME`, change a column's type, `SET NOT NULL`, `TRUNCATE`, `DELETE`, add a `NOT NULL` column without a `DEFAULT`, or add a `UNIQUE`, `CHECK` or `PRIMARY KEY` constraint or unique index to a table that already exists; the one exception is a `CHECK (column IN ('A', 'B')) NOT VALID` over an enum's names, which a later script validates (`EnumColumnConstraintTests`). Such a script alters one existing table, because it holds every table it has altered, reads included, while it waits for the next; and it never leaves out a name an earlier check on the column allowed, which the previous build still writes: that takes a Contract script. A `FOREIGN KEY` added to a table that already exists is named (`ADD CONSTRAINT fk_...`), added `NOT VALID` and checked by `VALIDATE CONSTRAINT` in a later script, because adding it validated scans every row while both tables are locked; the test fails a key no later script validates, a column added with an inline `REFERENCES`, and a validated key anywhere in an `ALTER TABLE` with several actions. The test reads the script's text, so it cannot see a statement a `DO` block builds with `format()` or by joining strings: write the `ALTER TABLE` out. Backfills (`UPDATE`), nullable columns, defaulted columns, new tables and plain indexes are fine, and so is a `BEFORE TRUNCATE` trigger that refuses one: only a statement that starts with `TRUNCATE` counts.
- `NNNN_Contract_Name.sql` removes what an earlier Expand made redundant, in a later release, and names it in a header: `-- completes: 0010_Expand_Name.sql`. The test checks the named script exists with a lower number; that it shipped in an earlier release is the deploy pipeline's rule, not the test's. The foreign-key rule holds for a Contract script too: a validated key reads every row under the same locks in either phase.

A rename is two releases: Expand adds the new column and the code writes both; Contract drops the old one once no deployed build reads it. Scripts 0001 to 0009 keep their names because renaming an embedded script re-runs it under DbUp.

## Connection-string resolution

Two resolvers, deliberately different:

- **API** (`src/StarterApp.Api/Program.cs`): `GetConnectionString("database") ?? throw ...` — only `database`, no fallback. Aspire injects it; a misconfigured deployment fails loudly rather than quietly using the wrong database.
- **DbMigrator** (`src/StarterApp.DbMigrator/Program.cs`): `database` → `postgres` → `DefaultConnection`, for a migration run by hand outside Aspire. Nothing in this repository sets the last two (`docs/tracker/open/2026-12-13-removals-that-wait-on-the-owner.md`).

## Aspire wiring

```csharp
var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddAzurePostgresFlexibleServer("postgres")
                      .RunAsContainer(container => container.WithLifetime(ContainerLifetime.Persistent));
var database = postgres.AddDatabase("database");

var api = builder.AddDotnetProject("api", "../../src/StarterApp.Api/StarterApp.Api.csproj")
                 .WithReference(database)
                 .WaitFor(database);

var migrator = builder.AddDotnetProject("migrator", "../../src/StarterApp.DbMigrator/StarterApp.DbMigrator.csproj")
                      .WithReference(database)
                      .WaitFor(database);

builder.Build().Run();
```

Orchestration-owned infrastructure (PostgreSQL, Redis, Service Bus, Blob storage) is wired in AppHost; Aspire is the only supported local orchestration path. `ServiceDefaults` carries the shared cross-cutting setup: OpenTelemetry instrumentation, service discovery, resilience, health checks.
