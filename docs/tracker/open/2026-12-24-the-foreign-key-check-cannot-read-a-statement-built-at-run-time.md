# The foreign-key check cannot read a statement built at run time

- **Found:** 2026-12-24
- **Who can move it:** anyone
- **Waits on:** a decision on whether to refuse `format()` and string joins inside `EXECUTE` in a migration script

Found by a second agent's review of `MigrationCompatibilityConventionTests`. No script in the template does it.

## What is seen

The check reads a script's text. It finds `EXECUTE 'ALTER TABLE ... REFERENCES ...'` written as one literal, but a `DO` block that builds the statement with `format('ALTER TABLE %I ...', name)` or by joining strings can add a validated foreign key, or pass for the later `VALIDATE CONSTRAINT`, without the check seeing it. A text check cannot follow that. The migration reference now says to write the `ALTER TABLE` out; nothing enforces it. Refusing `EXECUTE format(` in enforced scripts would, at the cost of the scripts that use it for other statements.
