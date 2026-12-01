# The test that stops the frozen documents growing counts only their headings

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

Seen in `tests/StarterApp.Tests/Conventions/RecordFolderConventionTests.cs`, `FrozenFiles_MustNotGrow` (line 109). It counts the lines that start with `## ` in `docs/DECISIONS.md` and `docs/ARCHITECTURE_REVIEW.md` and fails when there are more than on 2026-12-01.

A line added under an existing heading adds no `## ` line, so it still passes. So the test does not hold the rule in `AGENTS.md` that nothing is added to those two files.

Confirmed by reading the test.

A likely fix: pin each file's line count or a checksum.

## What was wrong

`FrozenFiles_MustNotGrow` pinned only the number of `## ` headings, so text added under an existing heading passed. It now also pins each file's size in characters, with line ends left out so a checkout with other line endings measures the same, as an upper bound: a file may shrink but not grow. Characters were chosen over lines because these files hold long paragraphs and table rows, and a sentence added to one adds no line. A correction that makes a file longer needs its number raised in the same change, which is the point at which someone looks.

Run: `RecordFolderConventionTests` passes on the files as they are, and `FrozenFiles_MustNotGrow` failed for `docs/ARCHITECTURE_REVIEW.md` with one line added under an existing heading, which was then removed.
