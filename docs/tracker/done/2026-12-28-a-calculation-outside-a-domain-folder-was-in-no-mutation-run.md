# A calculation outside a module's Domain folder was in no mutation run, and nothing said so

- **Found:** 2026-12-28
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-28

Found in a derived product, whose modules work out amounts in their `Contracts/` and `Application/` folders too.

## What was wrong

`run-mutation.sh` mutates each named module's `Domain` folder, and `MutationScopeConventionTests` asked only about those folders, so a module could be named, score well, and hold its sums where nothing was measured.

A file of a module that calls `decimal.Round` or `Math.Round` outside `Domain/` is now a place of its own: named by its path in `CALCULATIONS`, or listed in `ModulesNotMutated` with a reason. The named files are mutated in the modules' run, with their module's tests. The template has no modules, so it names nothing; a derived product meets the rule at its next merge.

Rounding is the mark because every amount of money ends in it. A sum that is never rounded is not seen by the rule and is named by hand. Stryker itself was not run with a named file here: the tests hold the arguments the script gives it.
