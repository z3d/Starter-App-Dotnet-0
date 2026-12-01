# The audit-timestamp test can stop checking an aggregate without saying so

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

Seen in `tests/StarterApp.Tests/Conventions/AuditTimestampConventionTests.cs`, `DiscoverAggregates` (line 15). It leaves out every entity that has a foreign key whose principal holds a navigation to it, on the reasoning that such an entity is a child inside another aggregate.

An aggregate that another aggregate merely lists is left out by the same rule. If `Customer` gained an `Orders` collection, `Order` would no longer be checked for its created and last-updated columns. The sample is protected, because the test also asserts that `Order` is found. A derived project's aggregates have no such assertion.

Confirmed by reading the test. No model was changed to show it.

A likely fix: leave out only an entity whose foreign key is an ownership, or a required relationship that deletes the child with its parent.

## What was wrong

`DiscoverAggregates` left out every entity whose parent held a navigation to it. It now leaves out only an owned type, or an entity whose parent holds a navigation to it through a required foreign key that deletes it with the parent, which is what makes it part of that aggregate. An aggregate that another one only lists stays in and keeps being checked. The sample's result is unchanged: `Order` and `Customer` are found and `OrderItem` is left out.

Run: `AnAggregateAnotherOnlyLists_IsStillAnAggregate` builds a three-entity model in the test (a holder, an entity it lists, an entity it holds and deletes) and failed under the old rule, which dropped the listed one. It and the other `Convention` tests pass under the new rule. Not covered: a child held through an optional foreign key, or one without cascade delete, now counts as an aggregate and is asked for the two timestamps, so a derived project with such a child will see the test fail and decide which it is.
