# A script renamed after it ran somewhere would run again, or stop the run

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found in a derived product that had to renumber scripts which had already run in one of its databases. The template has renamed no script, and its list of renames is empty.

## What was wrong

DbUp journals a script by its name. A script given a new number or name after a database ran it was, to that database, a new script: it ran a second time, or, when the build gave the old number to another script, the migrator's journal check refused the whole run. The only way through was to edit `schemaversions` by hand in every database that had run it, and the migrator's own message said so.

`RenamedScripts.All` lists each rename as an old and a new file name. The migrator makes the listed renames in the journal while it holds the migration lock, after waiting for any script still running and before the checks for an INVALID index and a renumbered script, so a listed rename is neither run again nor refused. A journal row is matched by its whole name or by the file name after the last namespace dot, and keeps its namespace. A database that never ran the old name is untouched. The two refusal messages now point at the list.

With the engine taking the list but not applying it, three tests failed: `ARenamedScript_IsNotRunAgain_AndTheJournalTakesItsNewName` (both cases: the renamed script ran again and failed on the table it had already made) and `AListedRename_WhoseOldNumberTheBuildGivesAnotherScript_IsRenamedFirst_AndNothingRunsAgain` (the run was refused). `EveryRenamedScript_IsHereUnderItsNewName_AndGoneUnderItsOld` holds every later entry to the scripts the build embeds.
