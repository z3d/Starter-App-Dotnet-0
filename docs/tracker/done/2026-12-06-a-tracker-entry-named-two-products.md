# A closed tracker entry named two products built from this template

- **Found:** 2026-12-06
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-06

A review on 6 December 2026 found two products' names in `2026-12-01-pii-alert-on-random-trace-id.md`. This repository is public and names no product built from it.

## What was wrong

The entry was written from the two products' scan results and carried their names over. It now says "two products built from this template". A search of the whole tree for every product's name found no other. The earlier wording stays in the history of this repository by the owner's decision: rewriting history would move the commit every product merges from. No test reads the wording, so none failed before the fix; a check would have to hold the names it looks for.
