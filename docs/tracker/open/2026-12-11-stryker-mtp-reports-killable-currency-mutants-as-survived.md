# Stryker's Microsoft Testing Platform runner reports three killable mutants in Money's currency lists as survived

- **Found:** 2026-12-11
- **Who can move it:** an agent
- **Waits on:** a Stryker.NET release that fixes it, or a run that shows the cause

Seen on 11 December 2026, the first run of `tests/mutation/run-mutation.sh` after the move to xUnit v3, which also moved Stryker.NET 5.1.0 to its Microsoft Testing Platform runner (`--test-runner mtp`, `docs/decisions/2026-12-11-tests-run-on-xunit-v3.md`). `StarterApp.SharedKernel` scored 95% (60 killed, 3 survived), against 100% on 10 December under VSTest; `StarterApp.Domain` scored 90%, as before. The three survivors are the string mutations of the currency lists in the static `NonTwoPlaceMinorUnits` table, `src/StarterApp.SharedKernel/ValueObjects/Money.cs` lines 13 to 15.

They are killable: emptying the line 13 list by hand and running `dotnet test --filter "FullyQualifiedName~StarterApp.Tests.Domain"` failed 2 of 260 tests. So the run reports a survival the tests would catch.

The cause is unconfirmed. Each mutant sits in a static field initializer, which runs once per test process; stryker-net issue 4018 reports a static initializer mutant under the MTP runner of 5.1.0 that is killed alone and survives after an earlier mutant, which fits but was not checked here. Stryker.NET 5.2.0 was not tried. Until it is settled, a score from this runner below the last VSTest one is checked mutant by mutant before it is believed.
