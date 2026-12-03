# The frozen documents' test fails on a one-character correction and passes a new entry that replaces as much text

- **Found:** 2026-12-02
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-03

Seen in `tests/StarterApp.Tests/Conventions/RecordFolderConventionTests.cs`, `FrozenFiles_MustNotGrow`, which since 2 December 2026 pinned each frozen file's size in characters as an upper bound equal to its size on that day ([the entry that added it](2026-12-01-frozen-files-test-counts-only-headings.md)).

Two things were seen in a repository made from this template, on 2 December 2026:

- A change that marked an old entry as fixed made the file longer and had to move the number. The same holds for a corrected link or a typing error: one character more fails the build.
- A pull request that added an entry passed its own checks, because they ran before the pin reached `main`, and broke `main` once both were there. Any new rule can meet an open pull request that way once. With a pin equal to the file's exact size it happens again on every correction that two branches make at once, since each moves the same number.

Read in the test, not seen happen: the pin does not hold the rule it is there for. An entry added while as many characters are deleted elsewhere in the file passes.

## What was wrong

The test measured the file's size, and the rule in `AGENTS.md` is about entries: nothing new is added to `docs/DECISIONS.md` or `docs/ARCHITECTURE_REVIEW.md`. A pinned size has to be moved by hand whenever an old entry is corrected, and no count tells a correction from an entry well enough to be worth that.

The size pin is removed (owner, 3 December 2026). The test again counts only the `## ` headings, as it did before 2 December, so a new section fails and a correction passes with no number to move. Text added under an existing heading passes the test; `AGENTS.md` says not to write it and that a reviewer refuses it. A pin on the lines with text was tried first the same day (`e082a94`) and taken out again as more machinery than the rule needs.

This reopens what [the entry of 1 December](2026-12-01-frozen-files-test-counts-only-headings.md) closed, on purpose.

Run: `RecordFolderConventionTests` passes on the files as they are. `FrozenFiles_MustNotGrow` failed for `docs/ARCHITECTURE_REVIEW.md` with one `## ` section added and passed with one list item added; both were then removed.
