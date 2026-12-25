# A limit on time or money has a property over its whole range, and every domain rule is in the mutation run

- **Date:** 2026-12-25
- **Decided by:** the owner (a check that fails the build, in place of a note); delegated to Claude Code (its shape)
- **Status:** Accepted

A rule in a derived project compared two times of day by subtracting them. In .NET that wraps round midnight, so leaving half an hour early read as 23 hours late. Its test tried only a late one. The weekly mutation run would not have shown it: tried on that code with a test on each side of the limit, it reported every planted fault in the logic noticed, and the rule was still wrong. It had also never looked at that module: for weeks its run passed having scored nothing, and then stopped at a mistyped argument.

Four checks follow, each failing the build or the run:

- `BannedSymbols.txt` refuses one `TimeOnly` less another.
- `LimitConventionTests`: a domain constant that is a span, a time of day, an amount, or a number named by its unit (`...Minutes`, `...Days`) is named in a property under `Fuzzing/`, or in `LimitsNotFuzzed` with the reason. The property runs over the ordinary values and not the edges alone. A text length or a count is left to boundary tests. The check sees that a property names the limit, not that the property is a good one.
- `MutationScopeConventionTests`: the shared kernel, each Domain project and each module with a `Domain` folder is in `PROJECTS` or `MODULES` of `run-mutation.sh`, or in `ModulesNotMutated` with the reason.
- `run-mutation.sh` fails when a named project or the modules have nothing to score. `MutationScriptTests` runs it against a stand-in that knows only Stryker's own options.

The alternatives were a note for each project to act on, which nobody has to do, and a rule about test names, which would hold the wording and not the range.

A derived project meets this at its next merge from the template. It lists what the tests name in `LimitsNotFuzzed.cs` and `ModulesNotMutated.cs`, with one tracker entry behind each list, then works the lists down, time and money first. Both files are the project's own: keep its side in a merge.

**Re-add trigger:** None: the lists are the way to leave one out.
