# A Contract script could add a validated foreign key

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

Found by a second agent's review of the foreign-key check in `MigrationCompatibilityConventionTests`. No script in the template does it.

## What was wrong

The check ran over Expand scripts only. Its reason is the lock: adding a key validated reads every row while writes to both tables wait. That is as true of a Contract script as of an Expand one, since both run against a database that is serving traffic, so a Contract script is now held to the same rule: named, `NOT VALID`, validated by a later script. A Contract script may still be the one that runs `VALIDATE CONSTRAINT`.

The scan is now a function over a list of scripts, `ForeignKeyFailuresIn`, so it is tested on made-up ones. `TheForeignKeyCheck_HoldsAContractScriptAsItHoldsAnExpandScript` failed for the Contract case while the scan still kept to Expand scripts ("The collection was empty") and passes now.
