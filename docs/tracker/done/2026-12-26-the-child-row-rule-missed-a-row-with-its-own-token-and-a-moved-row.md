# The child-row rule missed a row with its own token and a row moved between parents, and scanned every tracked row per value

- **Found:** 2026-12-26
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-26

Found in a derived product's review of `DomainEventsInterceptor`'s rule that a change to a child row writes its aggregate's own row. The code here was the same. No type in the template has either shape, so no caller could reach the first two here.

## What was wrong

Three things in `MarkAggregatesWhoseChildRowsChange`.

- Only an `AggregateRoot` was written. A row that is no aggregate but has a concurrency token of its own and child rows was left as it was when a child changed alone, so two writers that each changed its children both saved. Such a row is now written as an aggregate is, and having been written it counts as a changed child of the row above it, so that row is written too.
- A child row moved from one parent to another wrote only the parent it joined: the parent it left was looked for by the row's current foreign key. It is now looked for by the original value as well, and both are written.
- The owner of a changed owned value was found by scanning every tracked entry for each value. Owners are now found by key. Saving 4,000 rows whose owned value was replaced, in the in-memory provider on one machine, took 3,227 ms before and 371 ms after; that is one measurement, not a test.

`DomainEventsInterceptorTests.AChildAddedToARowThatIsNoAggregateButHasItsOwnConcurrencyToken_WritesThatRow_AndTheAggregateAboveIt` failed before the change (one row written of the three expected) and `AChildRowMovedToAnotherAggregate_WritesTheOneItLeftAndTheOneItJoined_AndNoOther` failed too. The lookup by key has no test that failed first: the existing case "replace a value a line owns" holds its behaviour.

What a derived project checks when it takes this: a row with a concurrency token of its own and a collection of child rows now conflicts when two saves change its children at once, and so does the aggregate above it. Where that is not wanted, see `docs/tracker/open/2026-12-26-a-child-row-the-database-guards-could-leave-its-parent-unwritten.md`.
