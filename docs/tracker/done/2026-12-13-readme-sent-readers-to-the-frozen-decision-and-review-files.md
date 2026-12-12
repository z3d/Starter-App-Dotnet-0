# The README sent readers to the frozen decision and review files

- **Found:** 2026-12-13
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-13

`README.md` named `docs/DECISIONS.md` as where decisions are recorded and `docs/ARCHITECTURE_REVIEW.md` as where open work is kept, in its opening, in "Where the rules live" and in "Documentation". It named neither `docs/decisions/` nor `docs/tracker/`.

## What was wrong

Both files have been frozen since 2026-12-01 (2453af8), when each decision and each tracker entry became its own file. The README was not changed with them, so a reader looking for a recent decision or for what is open was sent to history. It now points at `docs/decisions/` and `docs/tracker/` first and names the frozen files for entries before 2026-12-01. A derived product that copied the README's wording checks its own.
