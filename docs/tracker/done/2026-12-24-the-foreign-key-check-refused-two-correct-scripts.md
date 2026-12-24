# The foreign-key check refused a deferrable NOT VALID key and the word REFERENCES in a literal

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found by a second agent's review of the foreign-key check in `MigrationCompatibilityConventionTests`. No script in the template was refused; these are scripts a derived project could write.

## What was wrong

The check wanted `NOT VALID` as the last words of the action. PostgreSQL takes a constraint's attributes in any order, so `... NOT VALID DEFERRABLE INITIALLY DEFERRED` is a correct `NOT VALID` key (run against PostgreSQL 16: the key is added with `convalidated` false) and was refused as validated. `NOT VALID` may now be followed by `DEFERRABLE`, `NOT DEFERRABLE`, `INITIALLY DEFERRED` and `INITIALLY IMMEDIATE`.

It also took any action that holds the word `REFERENCES` for a foreign key: a `CHECK` or a `DEFAULT` whose text holds the word, or a quoted column of that name inside a `CHECK`, was refused. String literals are now emptied before an action is read, and `REFERENCES` counts only outside brackets, where the key's own keyword always sits. A literal that says `NOT VALID` no longer counts as the attribute either. The statement inside `EXECUTE '...'` in a `DO` block is still read, and a `NOT VALID` key there, refused before because of its closing quote, passes.

Seven new cases of `TheForeignKeyCheck_AllowsANotValidKeyAndAKeyOnANewTable` failed before the change and pass after it; the three new refusal cases passed before and after.
