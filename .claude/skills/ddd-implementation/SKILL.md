---
name: ddd-implementation
description: Domain entities, value objects, ownership stamping, and the test-only Reconstitute pattern. Use when creating or modifying domain models.
user-invocable: false
---

# Domain Model Implementation

`src/StarterApp.SharedKernel/` holds what every domain builds on (`AggregateRoot`, `IDomainEvent`, `IStatusTransitions`, the domain exceptions, `Email` and `Money`) and never an entity or a concrete event; `src/StarterApp.Domain/` holds the sample domain. Read both before adding a type; `Product`, `Customer`, `Order`, `Money`, and `Email` establish the idiom.

## The rules

- **Entities:** private setters, protected parameterless constructor for EF, a public constructor that establishes every invariant, behaviour methods for every mutation. No public `SetId()`.
- **Owner-scoped aggregates take `ownerSubject`/`tenantId` in the public constructor** and validate via `OwnershipDefaults.Validate(...)`. An aggregate constructible without ownership will eventually be constructed without it — `DomainConventionTests.OwnerScopedAggregates_MustNotExposeOwnerlessPublicConstructors` closes that door.
- **Aggregates overriding `RecordCreation()` mint `Guid.CreateVersion7()` in the constructor.** Creation events are captured into the outbox *before* `SaveChanges`, so a database-generated Id doesn't exist yet.
- **Value objects: static factory that validates and normalizes**, `Equals`/`GetHashCode` overridden plus `IEquatable<T>`, embedded in the owning entity — never a parallel entity/value pair. Normalization is the easy-to-skip part: `Money.Create` upper-cases and requires exactly three ISO letters, and it refuses an amount with more places than the currency's minor units rather than round it (`docs/DECISIONS.md`). There is no default currency.
- **A status is changed only through the aggregate's `CanTransition`, and a final status has no way out.** Implement `IStatusTransitions<TStatus>` (`Order` is the example); `FinalStatusConventionTests` tries every edge out of each status `IsFinal` names.
- **`Reconstitute` is test-only.** It exists so property tests can build aggregates in arbitrary states without walking the state machine. Production handlers load tracked entities — `AsNoTracking` + `Reconstitute` + `Update` marks every column modified and loses concurrent writes.
- **`DateTimeOffset`, never `DateTime`** (convention-enforced).

## Depth

| Topic | Reference |
|---|---|
| Full entity/value-object code shapes, the Reconstitute rationale | [reference/model-shapes.md](reference/model-shapes.md) |

## Related skills

- `cqrs-patterns` — how handlers drive these aggregates
- `data-access` — how EF maps entities and embedded value objects
