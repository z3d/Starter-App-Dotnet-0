# Tracker

One file per piece of open work or defect found. `open/` holds what is still open and `done/` what is closed. The folder listing is the index: there is no list to add a line to, so two pull requests that each record a finding never touch the same file.

Entries from before 2026-12-01 stay in [`../ARCHITECTURE_REVIEW.md`](../ARCHITECTURE_REVIEW.md), which is frozen, and the dated review records in [`../reviews/`](../reviews/). Search all three: `grep -rn '<term>' docs/tracker docs/ARCHITECTURE_REVIEW.md docs/reviews`.

## Name

`YYYY-MM-DD-short-topic.md`: the date it was found and a few lower-case words joined by hyphens. Never a number; numbers race between branches the way migration numbers do. The name stays the same when the entry moves to `done/`.

## Format

```markdown
# What was seen, in one sentence

- **Found:** YYYY-MM-DD
- **Who can move it:** an agent / the owner / ...
- **Waits on:** nothing / the owner's decision on ... / ...

What was seen, where (the screen, endpoint, test or file), and what is confirmed and what is not.
```

- The header lines come straight after the title, one per line, in that form.
- A defect left unfixed says that its cause is unconfirmed until it is confirmed.

## Closing an entry

In the pull request that fixes it, `git mv open/<name> done/<name>`, then add a header line and a paragraph:

```markdown
- **Done:** YYYY-MM-DD

## What was wrong

The cause, the fix, and the test that failed before it.
```

`RecordFolderConventionTests` checks the name and the header of every entry, and that one in `done/` has its **Done** line and its "What was wrong" paragraph.
