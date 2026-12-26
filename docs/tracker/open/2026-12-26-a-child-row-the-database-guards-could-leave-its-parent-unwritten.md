# An idea: a child row whose rule the database itself holds could leave its parent's row unwritten

- **Found:** 2026-12-26
- **Who can move it:** an agent, once a type in the template or a second derived project needs it
- **Waits on:** a row here that the database guards, to show it with

`DomainEventsInterceptor` writes a parent's row whenever a child row under it changes, so that two saves cannot each pass a rule the parent holds across its children. Where the database holds that rule itself, the write buys nothing and costs every writer a conflict.

Measured in a derived product: a parent with many insert-only child rows, whose rule across those rows is held by deferred triggers at commit. Eight unrelated inserts under one parent, sent together, answered 200 once and 409 seven times. That product added a marker interface a child row type carries (a row whose rule across its siblings the database holds itself); a change to such a row writes nothing above it, and the eight then all succeeded.

Not taken into the template: no row here is guarded by the database across its siblings, so the marker would have no carrier and its test would have to invent the triggers as well as the rows. What it would be: an empty interface in `StarterApp.SharedKernel/Abstractions`, one clause in `MarkAggregatesWhoseChildRowsChange` that leaves such an entry out of the changed set, and a PostgreSQL test with a deferred constraint trigger and concurrent inserts. The risk it carries is the reason to wait for a real case: the marker on a row the database does not in fact guard takes the rule away without a failing test.
