# The audit-timestamp test can stop checking an aggregate without saying so

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `tests/StarterApp.Tests/Conventions/AuditTimestampConventionTests.cs`, `DiscoverAggregates` (line 15). It leaves out every entity that has a foreign key whose principal holds a navigation to it, on the reasoning that such an entity is a child inside another aggregate.

An aggregate that another aggregate merely lists is left out by the same rule. If `Customer` gained an `Orders` collection, `Order` would no longer be checked for its created and last-updated columns. The sample is protected, because the test also asserts that `Order` is found. A derived project's aggregates have no such assertion.

Confirmed by reading the test. No model was changed to show it.

A likely fix: leave out only an entity whose foreign key is an ownership, or a required relationship that deletes the child with its parent.
