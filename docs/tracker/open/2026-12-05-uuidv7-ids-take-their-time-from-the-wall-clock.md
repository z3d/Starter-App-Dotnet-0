# UUIDv7 ids take their time from the wall clock, so they go backwards when the host steps it back

- **Found:** 2026-12-05
- **Who can move it:** an agent
- **Waits on:** nothing

In a product built from this template, ids made with `Guid.CreateVersion7()` went backwards while a CI runner's wall clock was stepped back by 1.12 seconds. The application clock no longer does (`docs/decisions/2026-12-05-the-application-clock-gives-every-call-a-later-time.md`), but the ids do not read it: `Guid.CreateVersion7()` reads the system clock itself.

Moving them to the application clock (`Guid.CreateVersion7(timeProvider.GetUtcNow())`) was looked at and not done, for two reasons:

- **It would not make ids a tie-breaker.** A v7 id holds the time to the millisecond and fills the rest at random; .NET keeps no counter within a millisecond. Run on 5 December 2026 with .NET 10: of 999 ids made in order from times inside one millisecond, 510 sorted after the one before, which is chance. Ids from the application clock would stop going back by more than a millisecond, but two made in the same millisecond, which is every pair made during a step, still sort at random. Order records by their time, which is now strictly increasing within a process, not by id.
- **They are made in nine places across three layers**, with no single factory: `Order`'s public constructor (`src/StarterApp.Domain/Entities/Order.cs`, which may not read a clock: aggregates never touch time), `CreateOrderCommand`, `OutboxMessage.Create`, `OutboxProcessor` (the claim id), `NpgsqlJobRunRecorder` (twice), `PayloadCaptureSink`, `CorrelationContext` and `AzureBlobPayloadArchiveStore`. `DomainConventionTests` checks only that an aggregate's public constructor calls a method named `CreateVersion7`. Holding them all to the application clock needs a factory every one of them takes, a change to the aggregate rule that ids are minted in the constructor, and a convention test that bans the parameterless call.

What is wanted before it is worth doing: a rule in a derived product that orders by id, or an index whose insert order matters across a step. Until then, the guidance is that ids identify and times order.
