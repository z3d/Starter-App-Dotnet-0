# Command Handler Exemplars

The consistency toolset (`tests/StarterApp.Tests/Consistency/`) reports two measurement layers for command handlers: structural distance from the exemplar centroid and per-feature divergence. StarterApp keeps each command and its handler in the same `FooCommand.cs` source file; the cohort measures the handler type.

## Exemplars

<!-- Tests parse exemplar names from bold-backtick lines and dependency counts from "N dependencies". -->

**`CreateProductCommandHandler.cs`** — Simple create command. Builds a value object, stamps the owner scope, creates a product aggregate, saves once, logs the operation, and returns a DTO inline. Pinned as the basic write shape. 3 dependencies (ApplicationDbContext, IOwnerOnlyPolicy, ILogger).

**`UpdateOrderStatusCommandHandler.cs`** — Tracked aggregate mutation with cross-entity cache invalidation. Loads an order with its item collection, verifies owner access, applies a domain state transition, saves once, and — when the transition cancels the order and restores product stock — invalidates the affected products' cache before mapping through `OrderMapper`. Pinned as the order-state transition shape. 4 dependencies (ApplicationDbContext, ICacheInvalidator, IOwnerOnlyPolicy, ILogger).

**`DeleteCustomerCommandHandler.cs`** — Void mutation with a guard query. Loads a tracked customer, verifies owner access, checks for dependent orders, removes the aggregate, saves once, invalidates the customer cache, and logs both success and failure paths. Pinned as the delete-command shape. 4 dependencies (ApplicationDbContext, ICacheInvalidator, IOwnerOnlyPolicy, ILogger).

## What the toolset measures

| Layer | Good at detecting | Not good at detecting |
|-------|------------------|----------------------|
| **Structural distance** (Mahalanobis with Ledoit-Wolf shrinkage, features z-scored against the cohort) | Shape anomalies — handlers with unusual complexity, dependencies, try/catch, private helpers, cache invalidation, or entity loads | Business correctness; domain/application tests own that |
| **Per-feature divergence** | Direct lists of members that differ on a single feature | Subtle multi-feature interactions |

## Features

| Feature | Why it's meaningful |
|---------|--------------------|
| `IlByteSize` | Complexity proxy across the handler and async state-machine methods |
| `ConstructorDependencyCount` | Handlers should stay small. In the template's sample every owner-scoped mutation adds `IOwnerOnlyPolicy` as a standard dependency; a derived project that prunes per-person owner scoping rewrites this line onto its own handlers |
| `HasLogger` | Handlers log through an injected `ILogger<T>` (a static `Serilog.Log` call is banned in `BannedSymbols.txt`); handlers without diagnostics are drift |
| `HasCacheInvalidator` | Mutations for cacheable entities should invalidate entity cache keys |
| `HasTryCatch` | Explicit exception handling is rare and worth review |
| `PrivateMethodCount` | Helper extraction changes handler shape and may signal complex orchestration |
| `EntityLoadCount` | EF read count distinguishes simple mutations from orchestration-heavy writes |
