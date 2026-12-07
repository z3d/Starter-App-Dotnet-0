# The application's clock gives every call a later time than the one before, but leads its source by at most five seconds

- **Date:** 2026-12-08
- **Decided by:** delegated to an agent (the code is commit `24bc515`, 7 December 2026; this file records it)
- **Status:** Accepted
- **Replaces:** 2026-12-05-the-application-clock-gives-every-call-a-later-time.md

`DatabasePrecisionTimeProvider` still trims the wall clock to whole microseconds, and still hands out the latest time plus one microsecond when the wall clock is not later than the latest it gave. It does so only while the latest is at most `MaxLead` (5 seconds) ahead of the wall clock; further ahead than that, it returns the wall clock's time. The alternative was the 5 December rule, with no cap.

With no cap, a forward jump of the wall clock that was then corrected (a virtual machine resumed, an NTP step) left the clock at the jumped time: every call returned that time plus a microsecond until real time caught up, so for as long as the jump every change was stamped in the future, the clock stood still, and the day could be wrong. The steps back the 5 December decision was made for are far shorter: the longest measured, on a CI runner, was 1.12 seconds, well inside five seconds, so through those every call still gets a later time than the one before. Of the three things the 5 December decision said a cap would have to do when reached, this one follows its source: past five seconds it can give an earlier time than one already given.

**What it gives up.** Through a step back of more than five seconds the clock goes back with its source, so a change made after the step can be dated before one made just before it. A product's rules that take the latest record by time can then read an older record as the latest, as they could before 4 December (`docs/tracker/open/2026-12-05-uuidv7-ids-take-their-time-from-the-wall-clock.md`). Each process still keeps its own latest time; a rule that orders records across processes needs a sequence from the database, not this clock.

**Re-add trigger:** a measured step back longer than five seconds on a host a product runs on, or a record read in the wrong order across one; then the rules that depend on order take a sequence from the database.
