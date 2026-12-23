# The reset test fails when PostgreSQL ends the late write and not the reset

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

`TestDatabaseResetTests.AResetThatLosesADeadlockToALateWrite_ResetsAgain_AndCompletes` failed once in a derived product's full run of 4,267 tests, with "PostgreSQL ended the late write, not the reset". It passed alone before and after.

## What was wrong

The test, not the reset. PostgreSQL ends whichever session runs its deadlock check first once the two wait on each other. The reset checks once, a second after it starts waiting. On a busy machine the test's late write asked for its second table after that check, so the late write's own check found the deadlock and ended the late write, and the test failed having proved nothing.

The test now lets that reset finish and sets the deadlock up again on the next table, and fails only when no table made the reset lose. It passes three runs out of three alone. The busy path was not reproduced on purpose, so the cause is read from how PostgreSQL picks the session to end and from the one failure, not from a rerun.
