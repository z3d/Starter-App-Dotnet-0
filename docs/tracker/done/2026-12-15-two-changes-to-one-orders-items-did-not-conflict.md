# Two concurrent changes to one order's items did not conflict

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. An aggregate's concurrency token is the `xmin` of its own row. `Order.AddItem` and `Order.RemoveItem` on a loaded order change only `order_items` rows, so the order's row was not written, its `xmin` did not move, and two writers that each changed the items both saved; the checks the aggregate makes across its items (the item limit, the total limit, one currency) could be passed by each writer and broken by the pair. No route in the template changes the items of an existing order (they are added when it is created), so no caller could reach this here; it was open to the first handler a derived project writes on that shape. `DomainEventsInterceptor` now marks an unchanged aggregate's `LastUpdated` as modified when a row in one of its child collections, or a value such a row owns, is added, changed or removed in the save, so the aggregate's row is written under its token. `OptimisticConcurrencyIntegrationTests.ConcurrentChangesToOneOrdersItems_TheSecond_ThrowsConcurrencyException` (PostgreSQL, three cases) and `DomainEventsInterceptorTests.AChangeToAChildRowAlone_WritesItsAggregatesRow_AndNoOtherAggregates` (four cases) failed before the fix.
