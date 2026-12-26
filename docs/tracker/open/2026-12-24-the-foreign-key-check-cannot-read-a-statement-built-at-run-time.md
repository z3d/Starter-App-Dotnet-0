# The foreign-key check cannot read a statement built at run time

- **Found:** 2026-12-24
- **Who can move it:** anyone
- **Waits on:** a decision on whether to refuse `format()` and string joins inside `EXECUTE` in a migration script

Found by a second agent's review of `MigrationCompatibilityConventionTests`. No script in the template does it.

## What is seen

The check reads a script's text. It finds `EXECUTE 'ALTER TABLE ... REFERENCES ...'` written as one literal, but a `DO` block that builds the statement with `format('ALTER TABLE %I ...', name)` or by joining strings can add a validated foreign key, or pass for the later `VALIDATE CONSTRAINT`, without the check seeing it. A text check cannot follow that. The migration reference now says to write the `ALTER TABLE` out; nothing enforces it. Refusing `EXECUTE format(` in enforced scripts would, at the cost of the scripts that use it for other statements.

Four smaller limits of the same text check, named by a derived product's review and each seen here on 26 December 2026 with a probe case, not fixed: `CREATE TABLE IF NOT EXISTS t` in a script makes `t` count as new in that script even when it already exists, so a validated key on it passes (an allowed case in the test holds this on purpose, for a table the script does create); a `VALIDATE CONSTRAINT` written inside a string literal, or inside a procedure's body, counts as validating; and a quoted table name holding a character that is not a letter, digit, underscore or dot is not read, so a key on it passes. No script in the template has any of them. The review's fifth, that `EXECUTE format('... NOT VALID')` is refused, is not so here: it passes, and its later validation is asked for as for any other.
