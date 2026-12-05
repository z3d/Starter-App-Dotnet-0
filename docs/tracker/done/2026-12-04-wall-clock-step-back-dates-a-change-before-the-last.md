# The application's clock went back when the host stepped its wall clock back, dating a change before the one it follows

- **Found:** 2026-12-04
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-04

A derived project's integration test was refused with 409 on 3 December 2026: a change made a few milliseconds after another took an earlier time, and the aggregate refuses a change dated before its last one. The same test passed in the runs before and after it. The clock came from this template, so the template carries the same defect. No aggregate in this template refuses an earlier-dated change, so no test here failed from it.

## What was wrong

`DatabasePrecisionTimeProvider` (from commit 108bdc1) trimmed the wall clock to microseconds and went back with it. The build machine's WSL2 kernel steps its wall clock back when the host corrects it: `dmesg` holds a "Time jumped backwards" line 14 to 44 times an hour while gates run, so two reads a few milliseconds apart can come back in the wrong order. The clock now never goes back: it keeps the latest microsecond it has given and, through a step, gives that again until the wall clock passes it. Two reads within the same microsecond still return the same time. The clock now takes its wall clock through an internal constructor, so `DatabasePrecisionTimeProviderTests` steps a fake one back: `GetUtcNow_NeverGoesBack_WhenTheWallClockStepsBackwards` steps it back 250 ms, `GetUtcNow_RepeatsTheLatestThroughAStep_AndMovesOnOnceTheWallClockPassesIt` checks the repeat and the move on, and `GetUtcNow_CalledConcurrently_NeverReturnsLessThanATimeAlreadyReturned` holds the guarantee across threads. The clock before the fix could not be given a fake wall clock, so these tests were not run against it. Each process keeps its own latest time, so a change made on one replica just after another replica's change, across a step, is not covered. The repeat itself was a defect, since changes during a step all shared one time; from 5 December the clock gives every call a later time instead (`2026-12-05-changes-made-during-a-clock-step-share-one-time.md`).
