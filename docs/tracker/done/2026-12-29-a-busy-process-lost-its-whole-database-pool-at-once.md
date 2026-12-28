# A busy process asked for more connections than the server gives, and lost its whole pool at once

- **Found:** 2026-12-29
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-29

Found in a derived product, whose k6 gate failed on every run once its cached reads also asked the database something: a p95 of 2.67 s against 77 ms before, and 276 of 42,052 requests answered 500.

## What was wrong

Every failure was PostgreSQL's `53300`, "remaining connection slots are reserved". Npgsql's pool may open 100 connections and the server gave 97. Npgsql counts any error of class 53 as the server being down and clears the whole pool, so all of the process's connections were closed and opened again, over and over, at the moment it was busiest. The same build with a pool that fits the server passed the gate, with a p95 of 188 ms and no request failed.

`DatabaseAuthentication.CreateDataSource` keeps the pool at 40 unless the connection string names a size (`docs/decisions/2026-12-29-a-processs-database-pool-fits-the-server.md`, `docs/runbooks/deployment.md`, "The database's connections"). This repository was open to the same. What a published app should ask for is open (`docs/tracker/open/2026-12-29-the-published-apps-can-ask-for-more-connections-than-the-server-gives.md`).
