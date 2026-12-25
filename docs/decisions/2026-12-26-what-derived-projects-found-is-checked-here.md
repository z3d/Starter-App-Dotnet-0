# What derived projects found in a day of reviews is a check in the template

- **Date:** 2026-12-26
- **Decided by:** the owner (a check that fails, in place of a note); delegated to Claude Code (its shape)
- **Status:** Accepted

Each of these was a fault found in a derived project, and each would come back in the next one.

- **A sensitive value is where nobody said it is.** An account number was kept in a hash that anybody could undo, and in a table after its use was over. `SensitiveFieldTests` names the fields a project calls sensitive, finds every route that takes one, and posts made-up values that are taken, refused and unreadable. The value must be in no ordinary log line, no answer to somebody else, no event and no table but those named beside the field. A new route that takes the field fails the test until it says how to post to it. The payload archive is left out on purpose: it exists to audit payloads and keeps every body in full.
- **The assistant could propose what only a person should start.** It offered every write the person's scopes allowed. `AssistantWrites` now holds the writes it may propose, and those kept out with the reason. One in neither list is not offered, and the build fails until somebody decides.
- **An answer about somebody else's record held no name.** `LeakSweep` looked for the planted name, so a balance or a date by another person's id passed. It now also reports every answer about a planted id that says more than an empty list. The sample's sweep plants an order, whose answer has no name in it.
- **A change was sent in the next person's name.** After a 403 the web app asks for the current CSRF token and sends the change again. When somebody else had signed in, in another tab, it was sent as them. The page now starts again instead.
- **A 503 with a reason was read as "it may have been saved".** The API gives one only before it has done anything, so its words are shown.
- **An empty box was saved as zero.** `Number('')` is 0. `amountSent` sends no answer, and `fields.test.ts` fails on a bare `Number(...)` of what was typed in a request's body.
- **What was typed about one record was in the boxes of the next.** An amount typed for one loan stood ready to be paid on another. `fields.test.ts` finds a panel that is given a record's id, keeps something of its own or shows a part that does, and has no `key`. It does not see a record handed over whole, without its id.
- **A browser test left itself out on days the place was closed.** It passed, having looked at nothing. `browser-tests-run-every-day.test.ts` fails on a skip and on a test that returns early. One that depends on the browser's engine may still skip.
- **A script cut short could not be finished.** `DROP INDEX CONCURRENTLY` leaves the index invalid when it is cut short, the migrator asks for it to be dropped by hand, and the script then failed because it was gone. `MigrationCompatibilityConventionTests` asks for `IF EXISTS`.
- **The browser tests ran against another project's stack.** Two checkouts had the same port, and Playwright used the server it found there. `run-e2e.sh` now stops when its API or web port is taken.

A derived project meets these at its next merge. It lists its own fields in `SensitiveFieldTests.cs` and its own routes in `AssistantWrites.cs`, both of which it owns: keep its side in a merge.

What the tests do not see: a value shortened, hashed or encoded before it is kept, and a sensitive field under a name nobody listed. Those are for the reader of a change.

**Left with the projects that found them**, because the sample has nothing of the kind, so a check here would guard nothing: a second person who confirms a changed payee; dropping a stored number when its use ends; and an append-only trigger that has to name each new column.

**Re-add trigger:** None.
