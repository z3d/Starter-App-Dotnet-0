# The reset between integration tests can lose a deadlock to a write that lands after a test's last response

- **Found:** 2026-12-23
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-23

Two products built from this template each had a test fail before it started, with `40P01: deadlock detected` raised inside `TestDatabaseFixture.ResetDatabaseAsync`: one once on 19 December 2026, the other in two of six full runs on 23 December. In the second the database server's deadlock report named both statements: the reset's `TRUNCATE` of every table, and an `INSERT` into a log table that the API queues and writes on a timer after the response has gone. Not seen in this repository, whose only writer of that kind is the payload capture writer.

## What was wrong

The reset is one `TRUNCATE` that locks every table in turn. A host that writes a row after its response (a queued log or archive write) can hold one of those tables and ask for another the reset already holds, and PostgreSQL ends the deadlock by failing the reset, which fails the next test before it starts. Nothing in the fixture waited for such a write or tried the reset again.

`ResetDatabaseAsync` now runs the reset again, up to five times, when it loses a deadlock. A failed truncate changes nothing, and by the next try the late row has landed and is truncated with the rest. `TestDatabaseResetTests.AResetThatLosesADeadlockToALateWrite_ResetsAgain_AndCompletes` holds one table in a second session, waits until the reset holds another and waits for the first, then asks for the table the reset holds; it failed with 40P01 with the retry taken out and passes with it.

Left as it is: a row that lands after a reset has finished stays for the next test. No test was seen to fail on that.
