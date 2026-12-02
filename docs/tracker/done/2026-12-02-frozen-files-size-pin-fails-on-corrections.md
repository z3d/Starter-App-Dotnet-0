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

The test measured the file's size, and the rule in `AGENTS.md` is about entries: nothing new is added to `docs/DECISIONS.md` or `docs/ARCHITECTURE_REVIEW.md`. It now pins the number of lines with text in each file, beside the `## ` headings, as an upper bound. A new entry of any shape (a list item, a table row, a paragraph, a heading) adds a line and fails. A correction inside an existing line passes with no number to move.

What this gives up, on the owner's word of 3 December 2026 that the character pin was too brittle: a sentence added to the end of an existing paragraph adds no line and passes. That was the reason characters were chosen on 2 December.

Run: `RecordFolderConventionTests` passes on the files as they are. `FrozenFiles_MustNotGrow` failed for `docs/ARCHITECTURE_REVIEW.md` with one list item added under an existing heading, and passed with a word added to an existing line; both were then removed.
