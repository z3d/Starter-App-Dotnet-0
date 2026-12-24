# The foreign-key check in the migration convention test missed four ways to add a validated key

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found in a derived product, whose scripts add foreign keys to tables that hold rows. `MigrationCompatibilityConventionTests` refused `ALTER TABLE ... ADD CONSTRAINT ... FOREIGN KEY` without `NOT VALID` on a table an earlier script created, and nothing else. No script in the template adds a foreign key to an existing table, so no script here was wrong and none is excused.

## What was wrong

The check read one shape of statement. It passed a column added with an inline `REFERENCES` (`ADD COLUMN customer_id uuid NULL REFERENCES customers (id)`, with or without `COLUMN` or a constraint name), which PostgreSQL validates against every row while it holds both tables locked. It passed a validated key written as the second action of one `ALTER TABLE` when the first action said `NOT VALID`, because it looked for `NOT VALID` anywhere in the statement. It passed `ADD FOREIGN KEY ... NOT VALID` with no name, which leaves a key no later script can name to validate. And it never asked whether a `NOT VALID` key is validated at all, so a key could stay unvalidated for good.

The rule is now its own check, `ForeignKeyFailures`. It splits an `ALTER TABLE` on a table an earlier script created into its top-level actions, and for each action that holds `REFERENCES` it wants a name, `NOT VALID` at the end, and a later script that runs `VALIDATE CONSTRAINT` on that name. `ForeignKeysAddedBeforeTheCheck` is empty: every script from 0010 passes.

Run against the old check, the four new shapes were not refused (4 of 30 cases of `AnExpandScript_RefusesWhatThePreviousBuildCannotSurvive` failed). With the new check reading no action, `TheForeignKeyCheck_RefusesAValidatedKeyOnAnExistingTable` failed 7 of 7 and `TheForeignKeyCheck_RefusesANotValidKeyThatNoLaterScriptValidates` failed.

A review of the new check found it read only a statement that starts with `ALTER TABLE`, so a validated key added inside a `DO` block, which the old check refused, passed. The check now reads an `ALTER TABLE` wherever it sits in a statement; two `DO` block cases of `TheForeignKeyCheck_RefusesAValidatedKeyOnAnExistingTable` failed before that and pass after.
