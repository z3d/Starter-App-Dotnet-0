# The readiness test that counts pooled connections could count the session cache's own cleanup as the request's second connection

- **Found:** 2026-12-25
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-25

Found in a derived product, where `ReadinessOnePooledConnectionTests.AReadinessRequest_HoldsOnePooledConnectionAtATime_WhileItsDatabaseChecksWait` failed once in a whole-suite run with "One readiness request had 2 pooled connections waiting at once", the two being a readiness check's `SELECT` and `DELETE FROM public.browser_sessions WHERE expiresAtTime < $1`. The test here is the same, and it was made to happen here every time (below). It was not seen to fail by itself here.

## What was wrong

The test, not the product. No code under `src/` sends that `DELETE`. It is the session cache package's own cleanup: `Microsoft.Extensions.Caching.Postgres` 1.2.2 holds the text `DELETE FROM {0} WHERE expiresAtTime < @utcNow` (read from the package's assembly), and `PostgresCache.ScanForExpiredItemsIfRequired` starts it after a new cache's first operation without waiting for it. So a host's first readiness request, whose session check reads the cache, leaves that `DELETE` to run on a pooled connection of its own after the request has been answered. The test knew of it: it sent one readiness request first and waited for the host's connections to go idle before locking the tables. But the `DELETE` has not always started by then; when the thread pool is busy it starts after the wait, meets the locked table and is counted as the request's second connection.

The observer now leaves exactly that statement out of its count; the count itself is unchanged. `TheSessionCachesOwnCleanup_WaitingBesideAReadinessCheck_IsNotCountedAsTheRequests` makes the case happen every time: it holds an expired session row so the cleanup waits (the first readiness request is answered 200 while it does, which shows the cleanup is outside the request), then locks `schemaversions` and sends a second readiness request, so the cleanup and a readiness check wait side by side. It failed before the fix with 2 for 1. `OnlyTheSessionCachesOwnCleanupStatement_IsToldApart` holds the statement on both sides: the same `DELETE` on another table, with another predicate, with a second statement after it, or the health check's own `SELECT`, is still counted. The class passed five times out of five alone.

What it leaves true of the product: a readiness request holds one pooled connection at a time, and the package's cleanup holds one more, outside any request, for the length of one `DELETE`, when a host first reads the cache and then at the package's deletion interval. A package version that words its `DELETE` differently would bring the failure back; it would not hide a real one.
