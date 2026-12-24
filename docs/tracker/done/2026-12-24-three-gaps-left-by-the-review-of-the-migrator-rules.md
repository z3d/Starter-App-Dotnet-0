# Three gaps left by the review of the migrator rules

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found by a second agent's review of the rename list and the foreign-key check. No script in the template met any of them.

## What was wrong

- **A comment marker inside a string literal was cut as a comment.** `VALUES ('--'); ALTER TABLE ...` on one line hid the `ALTER TABLE` from every check in `MigrationCompatibilityConventionTests`, and `'/*'` hid everything up to the next `*/`. The checks now share `WithoutComments`, which matches a literal first and keeps it. Two cases of `TheForeignKeyCheck_RefusesAValidatedKeyOnAnExistingTable` failed before and pass now.
- **A rename given as a file name renamed the row of every namespace that has that file.** `RenamedScripts.Failures` now refuses a file name that two scripts of the build share and asks for whole journal names. `AFileNameTwoScriptsOfTheBuildHave_IsRefused_AndTheWholeNameIsAccepted` failed before and passes now.
- **A run that left a scratch database showed only "Test Collection Cleanup Failure".** The fixture now writes the databases' names to standard error before it throws. Not seen failing: it needs a test that leaks a database.
