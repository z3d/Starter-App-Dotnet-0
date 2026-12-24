# A list of renames that failed part-way left the journal half renamed

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found by a second agent's review of `RenamedScripts`. The template's list is empty, so no database was affected.

## What was wrong

`RenamedScripts.Apply` ran one `UPDATE` for each rename, each committed by itself. If one of them failed, the renames before it stayed and the rest were not made, so the journal matched neither the build before the renames nor the one after. All the renames of a run are now made in one transaction on the lock connection: all of them, or none.

The renames still come before the checks for an INVALID index and a renumbered journal, and stay in the journal when one of those checks then stops the run. Both are meant. The renumbered-journal check compares the journal with the build's names, so it needs the renames made first: a script that kept its old number in the journal would be refused as a clash with the script the build now gives that number. And a rename is right whether or not the run goes on, because the journal then names each script as this build does, which is what the next run of this build needs. What a rename cannot survive is a migrator built before it: that build knows the script by its old name, finds no such row, and runs it again. That is true of every rename however it is applied, and the migration reference now says so.

`MigrationRenameTests.AListOfRenamesThatFailsPartWay_LeavesTheJournalAsItWas` makes the second of two renames fail with a trigger on the journal. Before the change the first rename stayed ("Collections differ at index 0"); after it the journal is as it was.
