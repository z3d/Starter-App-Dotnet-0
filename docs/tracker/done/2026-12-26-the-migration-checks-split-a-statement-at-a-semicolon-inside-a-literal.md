# The migration checks split a statement at a semicolon inside a string literal

- **Found:** 2026-12-26
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-26

Found in a derived product's review of `MigrationCompatibilityConventionTests`. The test here was the same. No script in the template holds a semicolon inside a literal.

## What was wrong

The checks cut a script into statements at every semicolon before reading them. In `ALTER TABLE orders ADD COLUMN note text NOT NULL DEFAULT 'a;b', ADD CONSTRAINT ... FOREIGN KEY ... REFERENCES ...;` the actions after the literal lost their `ALTER TABLE`, so a validated foreign key on an existing table passed. The same cut was made in two more places: the look for a `VALIDATE CONSTRAINT`, which missed one written after such a literal, and the count of statements in a script that runs outside a transaction, which counted one statement with such a literal as two and refused it. All three now split outside string literals (`Statements`).

Three cases failed before the change: the validated key after a literal (no failure where one was expected), a `VALIDATE CONSTRAINT` after a literal in the script that added the key (not seen), and a single `CREATE INDEX CONCURRENTLY ... WHERE note <> 'a;b'` (refused as two statements). The class passes, 108 cases, and every script here still passes.

Four smaller limits of the same text check are recorded, not fixed, in `docs/tracker/open/2026-12-24-the-foreign-key-check-cannot-read-a-statement-built-at-run-time.md`.
