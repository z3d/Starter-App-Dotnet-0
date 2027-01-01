# A process's database pool is kept under the connections the server gives

- **Date:** 2026-12-29
- **Decided by:** the agent that found the fault; the size is the owner's to confirm
- **Status:** Accepted

`DatabaseAuthentication.CreateDataSource` gives a process at most 40 connections when its connection string names no size. A string that names one keeps it, and one that names only a minimum above 40 gets that minimum. The alternative was Npgsql's own default of 100 for each process, which a server of 100 connections, 3 of them kept back, cannot give even one.

A refused connection is not an ordinary failure to Npgsql. It counts any error of class 53 as the server being down and clears the whole pool, so the process loses its warm connections at the moment it is busiest and opens them all again.

Measured with the k6 gate of a derived product, the same build each time, one API on a local PostgreSQL 16 of 100 connections:

| Pool | p95 | Requests failed | Gate |
|---|---|---|---|
| 100 (Npgsql's default) | 2.67 s | 276 of 42,052, all `53300` | failed |
| 80 | 182 ms | 0 of 67,631 | passed |
| 40 | 188 ms | 0 of 68,337 | passed |
| 20 | 508 ms | 0 of 56,783 | failed by 8 ms on p95: requests queued, and nothing collapsed |

40 is the largest of the round sizes that leaves room for a second process on the same server.

The worker's inbox keeps a connection for a message while the message's work opens another, so it takes on at most half the pool at once: with every connection held by a claim, each would wait for one that none gives back.

A size for the published apps was tried and taken out: 8 fits a B1ms only while each app has one replica, and nothing published says so. It waits on the server's size and the replicas (`docs/tracker/open/2026-12-29-the-published-apps-can-ask-for-more-connections-than-the-server-gives.md`).

**Re-add trigger:** a pooler (PgBouncer) sits between the apps and the server, or Npgsql stops clearing its pool on `53300`.
