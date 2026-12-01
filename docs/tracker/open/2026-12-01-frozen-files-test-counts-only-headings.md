# The test that stops the frozen documents growing counts only their headings

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `tests/StarterApp.Tests/Conventions/RecordFolderConventionTests.cs`, `FrozenFiles_MustNotGrow` (line 109). It counts the lines that start with `## ` in `docs/DECISIONS.md` and `docs/ARCHITECTURE_REVIEW.md` and fails when there are more than on 2026-12-01.

A line added under an existing heading adds no `## ` line, so it still passes. So the test does not hold the rule in `AGENTS.md` that nothing is added to those two files.

Confirmed by reading the test.

A likely fix: pin each file's line count or a checksum.
