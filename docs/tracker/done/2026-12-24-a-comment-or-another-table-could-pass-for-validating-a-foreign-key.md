# A comment, or a statement on another table, could pass for validating a foreign key

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found by a second agent's review of the foreign-key check in `MigrationCompatibilityConventionTests`. No script in the template adds a `NOT VALID` key, so none was passed wrongly.

## What was wrong

To decide that a `NOT VALID` key is validated, the check searched the raw text of every later script for `VALIDATE CONSTRAINT <name>`. Three things followed. A commented-out statement satisfied it. A statement that validates a constraint of the same name on another table satisfied it, and constraint names are unique only within a table. And a quoted name (`VALIDATE CONSTRAINT "fk_x"`) was never found, so a correct script was refused.

The later script is now read as the check reads the script itself: comments and quotes removed, split into statements, and a statement counts when it is an `ALTER TABLE` on the same table (with or without `public.`) that holds `VALIDATE CONSTRAINT` and the name. The failure text names the table.

`ANotValidKey_IsValidatedOnlyByALaterStatementOnItsOwnTable` failed 5 of its 8 cases before the change (the two comments, the two on another table, and the quoted name) and passes after it.
