# Changes made while the host's wall clock was stepped back all got the same time, so their order was lost

- **Found:** 2026-12-05
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-05

A test in a product built from this template failed on a self-hosted Linux runner under WSL2. A consent was withdrawn and then granted again while the runner's wall clock was stepped back by 1.12 seconds. Both changes got one timestamp, and the rule "a withdrawal at or after the grant means withdrawn" read the fresh grant as withdrawn. The UUIDv7 ids of the two rows went backwards during the same step, so ordering by newest id did not separate them either. No rule in this template orders records by time, so no test here failed from it.

## What was wrong

`DatabasePrecisionTimeProvider` never went back (`2026-12-04-wall-clock-step-back-dates-a-change-before-the-last.md`), but it did so by repeating the latest time it had given until the wall clock passed it, so every call during a step got the same instant, and two calls in the same microsecond did too. It now hands out the latest time plus one microsecond whenever the wall clock is not later, by compare-and-swap, so every call in a process gets a later time than the one before. Why there is no cap on how far it runs ahead is in `docs/decisions/2026-12-05-the-application-clock-gives-every-call-a-later-time.md`. `DatabasePrecisionTimeProviderTests`: `GetUtcNow_ThroughABackwardStep_GivesEachCallALaterMicrosecond` and `GetUtcNow_WithinOneMicrosecondOfItsSource_StillGivesDistinctTimes` replace the two tests that pinned the repeat; with `GetUtcNow_ReturnsToItsSourcesTime_OnceTheSourcePassesWhatItGave`, `GetUtcNow_CalledConcurrentlyThroughSteps_GivesEveryCallerADistinctLaterTime` (8 threads through steps, every time distinct) and `TheSystemClock_GivesNoTwoCallsTheSameTime`, all five failed when run against the old clock. The ids still come from the wall clock: `2026-12-05-uuidv7-ids-take-their-time-from-the-wall-clock.md`.
