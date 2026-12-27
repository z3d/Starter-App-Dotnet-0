# Load that anybody can make never costs the archive a record

- **Date:** 2026-12-27
- **Decided by:** delegated to Claude Code (its shape); the failure policy per channel stays the owner's (`docs/DECISIONS.md`, "Failure policy is per channel")
- **Status:** Accepted

The capture runs before sign-in and before the rate limiter. Two hundred bodies of a megabyte sent at once, in 768 MiB, ended up to 48 captures a round for want of memory. HTTP is `FailOpen`, so the request went on, and what it did was in no record. Whoever sends the large bodies could do that to a change of their own.

- **All captures of a process share a memory budget in bytes** (`PayloadMemoryBudget`), a quarter of what the process may use unless `PayloadCapture:MemoryBudgetBytes` says otherwise. A body is charged forty bytes for each letter: itself, its masked copy, the archive's line and the bytes that are sent, at their dearest. The room is held until the line is in the archive. The background queue has its own bound beside it.
- **A body over 64 KB has its room before it is read, or it is refused**: 503 with `Retry-After`, before anything is done, and the archive says that it was asked. One that has been read waits ten seconds at most (`LargeBodyWaitSeconds`), in turn, whatever the channel's setting.
- **A smaller body is counted and never waits.** A flood of large ones costs other large ones time, or a 503, and an ordinary change nothing.
- **What is done already waits as long as it must**: an answer, a file, a message. Nothing is done and then left out for want of room.
- **A failure all the same** (the archive is down, a write is refused) is the setting's to decide, as before. With `FailOpen` the record is lost: it is counted (`starterapp.payload_capture.records_lost`) and logged as `Payload record lost:`, the words the alert looks for (`docs/runbooks/scheduled-jobs.md`, "Alert rules"). Nothing alerted on it before; the rule belongs to the hosting repository and has to be declared there.
- **A wait that is noticed** is logged, and stands in the record as `waitedForRoomMs`: it is spent before the request starts, where nothing else would show it.

Rejected: a number of places instead of bytes. Eight places bounded the masking, and the line that is built after it costs more.

`PayloadMemoryBudgetTests` sends that flood in a process with 768 MiB. Without the budget it fails.

**Re-add trigger:** None.
