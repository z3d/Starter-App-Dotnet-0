# Decisions

One file per decision. The folder listing is the index: there is no list to add a line to, so two pull requests that each record a decision never touch the same file.

Decisions made before 2026-12-01 stay in [`../DECISIONS.md`](../DECISIONS.md), which is frozen. Search both: `grep -rn '<term>' docs/decisions docs/DECISIONS.md`.

## Name

`YYYY-MM-DD-short-topic.md`: the date of the decision and a few lower-case words joined by hyphens. Never a number; numbers race between branches the way migration numbers do.

## Format

```markdown
# The title, a sentence saying what was decided

- **Date:** YYYY-MM-DD
- **Decided by:** the owner / delegated to <who> / ...
- **Status:** Accepted
- **Replaces:** 2026-11-02-the-older-decision.md

The choice, and the reasonable alternative it was chosen against.

Why.

**Re-add trigger:** the specific, falsifiable fact that would justify revisiting it, or "None" with the reason.
```

- The header lines come straight after the title, one per line, in that form.
- **Status** is `Accepted` or `Superseded by <file name>`. A decision is never deleted or rewritten to say the opposite: the new one is its own file with **Replaces**, and the old one's status changes to `Superseded by` the new one, in the same change.
- **Replaces** is optional. It names a file in this folder, or a path from the repository root followed by the section's title when it replaces an entry in the frozen file (`docs/DECISIONS.md "One type per file"`).
- The body follows `.claude/rules/recorded-decisions.md`: the choice, why, and the re-add trigger. A decision that belongs in that rule's table is added there too.

`RecordFolderConventionTests` checks the name, the header, and that every **Replaces** and **Superseded by** names a file that exists.
