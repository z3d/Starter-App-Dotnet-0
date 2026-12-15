---
name: cqrs-patterns
description: Writing command and query handlers — the CQRS split, single dispatch path, owner scoping, validator coverage. Use when implementing or modifying a handler, command, query, or validator.
user-invocable: false
---

# CQRS Implementation Patterns

Read a real handler before writing one. `docs/exemplars/command-handlers/` and `docs/exemplars/query-handlers/` hold the pinned exemplars the consistency cohorts measure drift against — they are the shape to match, and they stay current in a way a snippet here would not.

## The rules

- **Commands use `ApplicationDbContext` and return DTOs; queries use Dapper on `IDbConnection` and return ReadModels.** Never cross. `CqrsConventionTests` enforces the dependencies both ways, and `Queries_ReturnReadModels_AndCommands_ReturnDtos` the return types (a query that reads no table, like the assistant's, is listed there with its reason; a module's handler may instead return a record from its own `Contracts/`, never another module's).
- **One command or query per file**, named after it (`CreateOrderCommand.cs`), with its handler in the same file. Everything else is one type per file, except a DTO or read model with the small records only it uses. `CommandFileConventionTests` and `OneTypePerFileConventionTests` fail a grouped file (`docs/DECISIONS.md`, "One type per file").
- **No repository layer.** DbContext is already unit-of-work plus repository; the indirection bought nothing.
- **A command declares `ICommand` *and* `IRequest<T>`.** `ICommand` is a bare marker. A query declares only `IQuery<T>`, which already extends `IRequest<T>`. A command with no natural result returns `IRequest<Unit>` — there is no non-generic `IRequest`.
- **Commands:** load tracked entities with `.Include()`, mutate through domain methods, one `SaveChangesAsync(cancellationToken)`, invalidate the cache key *after* the save.
- **Queries:** list columns explicitly (no `SELECT *`), wrap every Dapper read in `PostgresRetryPolicy.ExecuteAsync`, return `null` on a miss rather than throwing.
- **Inject `IOwnerOnlyPolicy` and actually invoke it.** Convention tests IL-scan through async state machines for a real call — injecting without calling fails the build. → [reference/owner-scoping.md](reference/owner-scoping.md)
- **Every command and every query needs an `IValidator<T>`**, including trivial ones. This is deliberate for an agent-maintained codebase: it removes the judgment call about which requests "need" validation. Validators shadow domain guards, so when you change one, check the other — the guard throws as a last defense, the validator returns structured multi-error output for API UX.

- **The worker reaches a handler only through `IWorkerOperations`** (`src/StarterApp.Application/Infrastructure/Worker`), which sends the request through the mediator in the worker's process. A request the worker sends goes in `WorkerConventionTests.WorkerRequests`, its tables in `ApplicationRoleSetup.WorkerGrants`, and a case in `WorkerOperationsTests`.

Handlers live in `src/StarterApp.Application`, which both hosts run. Registration is `builder.AddApplication(connectionString)`, whose `AddMediator(typeof(IApplicationMarker).Assembly)` discovers every handler; the web host's own assembly holds none.

## Depth

| Topic | Reference |
|---|---|
| Owner scoping: the four convention rules, SQL predicates, create-vs-mutate asymmetry, `OwnerAuthorizationBehavior` | [reference/owner-scoping.md](reference/owner-scoping.md) |
| Mediator interface definitions and the marker-interface pairings | [reference/interfaces.md](reference/interfaces.md) |

## Related skills

- `ddd-implementation` — the aggregates handlers mutate
- `data-access` — EF configuration and migrations behind the command side
- `api-design` — how endpoints dispatch into the mediator
