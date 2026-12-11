# Handler and outbox tests run on PostgreSQL, and production code has no provider branches

- **Date:** 2026-12-11
- **Decided by:** the owner, on 11 December 2026
- **Status:** Accepted

The command handler tests and the outbox processor tests run on the shared PostgreSQL fixture (Testcontainers and Respawn, `[Collection("Integration Tests")]`). Production code no longer asks which database provider it is on: `CreateOrderCommandHandler` always opens its transaction and reserves stock with the atomic `UPDATE ... WHERE stock >= quantity`, and `OutboxProcessor` always claims with `FOR UPDATE SKIP LOCKED` inside a transaction and purges with `ExecuteDelete`. The read-change-write stock reservation, the LINQ claim and the load-and-remove purge that existed only for EF Core's in-memory provider are gone.

Chosen against keeping those tests on the in-memory provider with a second code path for it. That path made them fast and container-free.

Why. The in-memory provider has no transactions, no constraints, no row-level security and no real concurrency, so the SQL that runs in production (the atomic stock update, the locking claim, the bulk delete) was exactly what those tests skipped, and they proved the other branch instead. The two branches could drift apart with every test still green.

The cost: these tests need a container engine, carry `[Trait("Category", "Integration")]` and run in the integration group, not in the fast step or the pre-commit hook. The in-memory provider stays for the tests that only read the EF model or exercise an interceptor without the deleted paths.

`HousekeepingConventionTests.ProductionCode_MustNotBranchOnTheDatabaseProvider` fails on an `IsRelational(` or `IsInMemory(` call under `src/`.

**Re-add trigger:** None. A test that needs the database runs on the PostgreSQL fixture; one that cannot afford a container tests the logic without a database.
