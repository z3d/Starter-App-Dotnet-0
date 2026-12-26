# The build's rename list was applied to scripts that are not the build's

- **Found:** 2026-12-26
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-26

Found in a derived product.

## What was wrong

`DatabaseMigrationEngine.MigrateDatabase` used `RenamedScripts.All` for whatever scripts it was given. The list belongs to the embedded scripts: with one entry in it, every run over a test's own scripts would have been refused, since the entry's new name is not among them. The overload for an assembly now passes the list, and a caller with scripts of its own gives its own renames or none.

The list is empty here, so no test could fail first; a derived project with an entry in it met this.
