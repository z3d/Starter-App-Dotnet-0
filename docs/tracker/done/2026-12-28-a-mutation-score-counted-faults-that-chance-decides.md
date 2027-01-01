# A mutation score counted faults that only chance decides, so one floor passed here and failed there

- **Found:** 2026-12-28
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-28

Found in a derived product: one module scored 71% on a Mac and 59% on a CI runner with the same tests, and fell under its floor.

## What was wrong

Stryker plants faults in values set once when a class loads (`"static": true` in its report). A test sees one only if nothing loaded the class earlier in that process, which depends on the order and spread of the tests. `run-mutation.sh` scored them with the rest. It leaves them out of the score now; the report still lists them. In `MutationScriptTests` every made report holds one such fault, and three of its five cases failed before the change.

A score under `BREAK_AT` that rested on such faults moves with the merge, up or down.
