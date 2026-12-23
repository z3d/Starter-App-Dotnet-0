# A migration run that loses its lock connection lets a second run apply the same script

- **Found:** 2026-12-23
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-23

A review in a product built from this template reproduced it against `DatabaseMigrationEngine` on PostgreSQL 16: with a slow script running, it terminated the lock connection's server process and started a second run. The second run took the lock and applied the same script, so its effect and its journal row were there twice, and the first run went on to apply the script after it before failing. A network drop or a failover during a long concurrent index build would do the same.

## What was wrong

The migration lock belongs to one session and the scripts run on others, and nothing checked that the lock was still held. When the lock session was lost while a script ran, the lock was free though the script was still going and not yet in the journal.

Two things close it. Every script's session takes a second key, `ScriptLockKey`, shared, and holds it until the session ends; a run that takes the migration lock waits, polling, until it can take that key alone, which is when no script is running. And in front of every script its session checks that its own run's lock session still holds the migration lock: if it does not, the script fails before it changes anything and the run stops.

`MigrationLockLossTests.ARunThatLosesItsLockConnectionMidScript_AppliesNothingMoreAndFails_AndASecondRunWaitsThenAppliesOnlyWhatIsLeft` (a script in a transaction, and one outside) applied the slow script twice with the two calls switched off, and passes with them; the other 110 migration tests pass unchanged.

Left as it is: the lock session is still one connection, so a run whose lock connection is lost still fails and has to be run again. It now fails without doing harm.
