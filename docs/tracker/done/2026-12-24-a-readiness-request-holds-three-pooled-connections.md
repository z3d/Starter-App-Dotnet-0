# A readiness request holds up to three pooled connections at once

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found in a derived product by a test that sends every mapped route on a small pool and watches each connection a request opens: `GET /health/readiness` was the only route that held more than one. Which pairs overlapped varied between runs.

## What was wrong

The health check service runs the registered checks together, and three of the `ready` checks each take a pooled connection: `database` (through `ApplicationDbContext`), `database-schema` (reads the migration journal) and `browser-session-cleanup` (a cache read, then a count). One readiness request so held up to three connections, and on a pool that is small or busy a healthy replica could wait for them and answer late.

`DatabaseCheckTurn` is a single turn the three are registered through (`AddApiHealthChecks`), so they run one after another and a readiness request holds one connection at a time. The checks themselves are unchanged. Two readiness requests at once also take turns; each check is one short query.

`ReadinessOnePooledConnectionTests.AReadinessRequest_HoldsOnePooledConnectionAtATime_WhileItsDatabaseChecksWait` locks the two tables the checks read and counts the host's connections waiting at once: 2 before, six runs out of six, and 1 after, three runs out of three.
