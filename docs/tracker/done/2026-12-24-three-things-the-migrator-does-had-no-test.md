# Three things the migrator does before any script runs had no test of their own

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found by comparing the migrator's integration tests with those of a derived product, which holds the same engine to four more cases. The engine already did the right thing in each; nothing in `src/` changed.

## What was wrong

Nothing in the engine. Three behaviours were held by no test, so a later change could have lost them without a failure:

- An INVALID index that no script of the build made (a concurrent build run by hand that failed) stops the run before any pending script. The existing tests left the index behind with a script of the build. `MigrationIndexBuildTests.AnInvalidIndexLeftByHand_StopsTheRunBeforeAnyPendingScript`.
- A journal row that shares a number with a script of the build is accepted when the build's own script is already journalled under its own name; only a pending script whose number is taken is a clash. `MigrationJournalTests.AClashingRow_ForANumberWhoseBuildScriptIsJournalledUnderItsOwnName_IsAccepted`.
- A journal that holds the build's script under another namespace is refused: the existing test (`MigrationEngineEdgeTests.AJournalHoldingTheSameScriptUnderAnotherName_IsRefused_AndSaysTheNameChanged`) checked the refusal and its message, and now also checks that the journal is unchanged and a pending script did not run.

The fourth case, two runs started together over a concurrent build that both succeed, was already held by `MigrationIndexBuildTests.ARunWaitingForTheMigrationLock_DoesNotHoldUpAConcurrentBuildInTheRunThatHoldsIt`, so it was not added again.

The three passed on the engine as it was, as expected. None was seen failing against a broken engine.
