# Two cases of the mutation script test failed on a Mac, where seq 1 0 counts down

- **Found:** 2026-12-26
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-26

`MutationScriptTests.TheProjectsAndTheModules_AreBothRun_AndAScoreOfNothingFails` failed in the fast tests on macOS for its two "Nothing was measured" cases: the output read `Shared: 50` (or `Modules: 50`) where nothing should have been scored. It failed the same way alone, every time, so the pre-commit hook and the push gate could not pass on a Mac.

## What was wrong

The test, not the script. Its stand-in `dotnet` wrote one mutant per line of `seq 1 "$count"`. GNU `seq 1 0` prints nothing; the BSD `seq` on macOS counts down and prints `1` and `0`, so a count of nothing wrote two killed and two survived mutants and the run scored 50%. The stand-in now counts with a shell loop, which writes nothing for a count of nothing on both. The five cases pass on macOS; `tests/mutation/run-mutation.sh` itself does not call `seq`.
