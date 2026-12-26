---
name: module-authoring
description: Writing a module in a project derived from this template, above all the first one - the folder shape under Application/Modules, what other modules may reference, the schema each module owns, how a module registers, and the pruning the first module sets off. Use when adding a module, starting a project's first business capability, moving a capability into a module, or when ModuleConventionTests or DerivationConventionTests fails. Not for a handler inside an existing module, which is cqrs-patterns.
user-invocable: false
---

# Module Authoring

The template is a layered monolith with no module in it; a derived project becomes a modular monolith at its first module. Which parts apply: the rules and the test table hold for every module, in a new project or a mature one; "Order of work for the first module" is for the first only, and a later module skips its pruning step. A project taking later template commits reads the rules again for any the commits changed. Copy the shape of the pinned module in `docs/exemplars/modules/README.md`: it is compiled and checked by the same rules as a real one, and `BillingModuleTests` runs its migration script, registration, handler and read against PostgreSQL on the API's login.

## The rules

- **One folder per module, four parts.** `src/<App>.Application/Modules/<Name>/` holds `Contracts/`, `Domain/`, `Application/`, `Data/` and `<Name>Module.cs` at its root; its endpoints go in `src/<App>.Api/Modules/<Name>/`. The module is found by its namespace, so the namespace follows the folder.
- **Only `Contracts/` and `<Name>Module` are visible outside the module.** Another module, or the host, references a read interface (`I<Name>Reads`), an immutable record or an event in `Contracts/`, never `Domain/`, `Application/` or `Data/`. Contract types are interfaces, records or get/init-only classes, because they cross the boundary.
- **A module's events live in its `Contracts/`.** The domain event is the wire contract (`.claude/rules/recorded-decisions.md`), so it is public surface, raised by the aggregate in `Domain/`.
- **One schema per module, mapped by its own DbContext.** `<Name>DbContext` calls `HasDefaultSchema`, applies only the configurations in its own `<Name>.Data.Configurations` namespace, and maps nothing of another module's. It also maps the platform `outbox_messages` table in `public`, because `DomainEventsInterceptor` writes the events into it in the same save. `ApplicationDbContext` maps only `src/StarterApp.Application/Data/Configurations/` and never a module.
- **No SQL over another module's tables.** A cross-module read goes through that module's `Contracts/` interface. No foreign key or join crosses a schema.
- **A request holds one pooled connection at a time.** A cross-module read opens a connection of its own, so a handler closes its own connection before it calls another module's `Contracts/` read, and a check that needs another module runs before the handler's connection opens. With a pool of N, N requests that each hold one connection and wait for a second stall every request in the process until the pool times out. A write that must read another module inside its own transaction (under its lock) has that read run on the transaction's connection, lent to the other module, never on a new one; the template has no such write and so no lending mechanism, and the first module that needs one builds it. `OnePooledConnectionPerRequestTests` sends N requests at once on a pool of N for every route; a new route goes into its list.
- **Registration is one method.** `Add<Name>Module(this IServiceCollection)` registers the DbContext on the process `NpgsqlDataSource` with `TenantConnectionInterceptor`, `DomainEventsInterceptor` and `RecordVersionsInterceptor` (add `OwnerAuthorizationWriteGuard` only if the module keeps per-person owner scoping), and the module's `Contracts/` implementations. `AddApplication` calls it, so the API and the worker get the same services. The mediator and the validators are found by scanning the application assembly, so handlers need no registration.
- **Every module has a row in `ModuleRegistry.Modules`** (`tests/StarterApp.Tests/Conventions/ModuleRegistry.cs`): its name, its schema and a function that builds its DbContext offline. The schema and SQL rules read only that list. A module that owns no data (no schema, no DbContext, an assistant that only calls a model, say) takes no row; it goes in `ModuleRegistry.ModulesWithNoData` with the reason, and `ModulesWithNoData_HaveNoDbContext` fails once it gains a DbContext or a listed name has no module.

## Order of work for the first module

1. Decide the name and the schema (lower case, one word). Write the Expand migration that creates the schema and its tables, each with `tenant_id`, its tenant policy and forced row-level security (`.claude/rules/backend.md`, `data-access`), in the shape of `tests/StarterApp.Tests/SyntheticModules/Scripts/Expand_CreateBillingSchema.sql`. It grants nothing: the migrator's role setup grants the API every table in every schema after the scripts run, and the worker only its `WorkerGrants`.
2. Write `Contracts/`, then `Domain/` (`ddd-implementation`), then `Data/`, then `Application/` (`cqrs-patterns`), then the endpoints (`api-design`), then `<Name>Module.cs`, and call it from `AddApplication`.
3. Add the row to `ModuleRegistry.Modules`. The skipped rules in `ModuleConventionTests` and `DerivationConventionTests` now run.
4. In the same change, prune as `docs/DERIVATION-PRUNING.md` says: the sample and the `<App>.Domain` project go, each support capability is kept by a module or removed with a re-add trigger, and a decision file replaces the "Layered monolith" entry.
5. Rewrite the teaching material onto the module: `TeachingMaterialConventionTests` lists each skill, rule, agent and exemplar that still names a sample type or file.

## Which test holds each rule

| Rule | Test |
|---|---|
| Only `Contracts/` and `<Name>Module` referenced from outside | `ModuleConventionTests.TypesOutsideAModule_MustReferenceOnlyItsContractsAndRegistration` |
| Own schema, own entities | `ModuleDbContexts_MustMapOnlyTheirOwnSchemaAndTheirOwnEntities`, `ApplicationDbContext_MustNotMapModuleEntities` |
| No SQL over another schema | `SqlLiterals_MustNotReferenceAnotherModulesSchema` |
| Contracts immutable, events in `Contracts/` | `ContractTypes_MustBeImmutable`, `ModuleIntegrationEvents_MustLiveInContractsNamespaces` |
| Every module in the registry | `EveryModule_HasARowInTheRegistry` |
| A module listed as owning no data has none | `ModulesWithNoData_HaveNoDbContext` |
| Tenant policy on every table | `TenantRowSecurityTests` |
| The module runs: its table, its outbox write in the same save, its tenant isolation | `BillingModuleTests` for the pinned module; a real module's own integration tests |
| The sample is gone | `DerivationConventionTests` |

`ModuleRuleProofTests` shows each rule failing on a synthetic module; read a failing case there before changing a rule.

## Related skills

- `cqrs-patterns`, `ddd-implementation`, `data-access`, `api-design` — the parts of a module
- `testing-strategy` — proving a new module rule fails
- `derivation` — the steps before and after the first module in a newly derived project
