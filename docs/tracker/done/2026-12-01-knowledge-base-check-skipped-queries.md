# The knowledge-base query check skipped non-SELECT queries and passed on none

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

`ReportingQueryTests.KnowledgeBaseVerificationQueries_ExecuteAgainstTheCurrentSchema` ran only queries starting with `SELECT`, so a `WITH` query was never checked against the schema, and it passed when it found no queries at all. Confirmed by running it against a temporarily broken `WITH` query, which it passed.

## What was wrong

The test filtered on a `SELECT` prefix and never asserted that it had found anything. It now runs every verification query and fails when the set is empty, the same rule as `NonEmptyConformance`. With one query temporarily rewritten as a `WITH` over a missing column, the old test passed and the new one failed on that column. `scripts/reporting/README.md` now names the check. Fixed in commit ccb8226.
