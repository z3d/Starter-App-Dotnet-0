# A list of renames could collapse a swap to one name, or rename another namespace's row

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found by a second agent's review of `RenamedScripts`. The template's list is empty, so no database was affected.

## What was wrong

The renames were applied one after another with nothing checking the list. A swap, A to B and B to A, left both rows named A. A chain listed out of order left a row at the middle name. And a rename matched a journal row by the file name after any namespace, so a bare old name renamed that file under every namespace in the journal, including rows this build did not write.

An entry now means one thing: the script's old name, and the name it has in this build. `RenamedScripts.Failures` refuses a list where a new name is not a script of the build, an old name still is, an old name is listed twice, or an entry renames nothing. That leaves no swap, cycle or chain to order: a new name is always a script the build has and an old name never is, so no entry can feed another. A script renamed twice is listed as two entries that end at its present name. `MigrateDatabase` checks the list before it connects to anything, logs each fault and runs nothing; `RenamedScriptsTests` runs the same check on the build's own list, so a bad entry fails the fast tests first.

A row is renamed only when its whole name is the old name under the namespace of the build's own script: the build's script `Build.Scripts.0007_X.sql` and the entry `0001_X.sql` to `0007_X.sql` rename `Build.Scripts.0001_X.sql` and no other row. An entry may give whole names on both sides, which is how a script moved to another namespace is listed.

This differs from "refuse a cycle or a chain that cannot be applied in order": no order is needed at all, which is simpler to hold and to explain.

Before the change, six cases in `MigrationRenameTests` failed: the five lists of `AListThatCannotBeApplied_IsRefusedBeforeAnythingRuns_AndTheLogNamesTheScript` ran and changed the journal, and `ABareOldName_IsRenamedOnlyUnderTheNamespaceOfTheBuildsOwnScript` found the other namespace's row renamed.

A second review found the list still matched too loosely: a new name was taken for a build script when it was any dot-separated end of the script's name (`sql`, or `Scripts.0007_X.sql`), and an entry could give a whole old name with a bare new one, which passed the check and then renamed nothing. A name now matches by its file name only when it is a file name, with one dot, and otherwise only as the whole name; an entry that gives one of each is refused. `RenamedScriptsTests.ANameThatIsOnlyTheEndOfAScriptsName_IsNotThatScript` and `AnEntryThatGivesOneFileNameAndOneWholeName_IsRefused` failed before that ("The collection was empty") and pass after.
