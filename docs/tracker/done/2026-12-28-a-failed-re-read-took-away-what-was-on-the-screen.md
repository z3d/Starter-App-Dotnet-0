# A record that could not be read again was taken off the screen, with what was typed beside it

- **Found:** 2026-12-28
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-28

Found in a derived product and confirmed here in three places: the sample's open customer, the assistant's cancel-order card and the list its cards choose a record from.

## What was wrong

A query that has data and then fails a later read reports an error beside the data. All three looked at the error first, so one lost answer after a save replaced the record, or the choice already made, with a message. The open customer also answered a failed read with words meant for a save ("it may or may not have been saved").

What is held now stays unless the API answers 404 (`heldIn`), and what holds nothing says whether there is none or it could not be read (`NoRecord`). `fields.test.ts` reads every page and card and refuses one that gives way to a failed read. The two places in components were named by that rule before the fix; the three re-read tests failed before it. Their first version passed on the fault, because the client tells its screens a turn after the read ends: `web/src/test/read-again.ts` waits for that.
