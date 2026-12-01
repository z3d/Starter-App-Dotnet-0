# A merge from the starter can leave C# files at the starter's paths in a derived project, where no project compiles them

- **Found:** 2026-12-02
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

Seen merging the starter into a derived project. Where the derived project had deleted a starter file, or had rewritten one so far that git no longer matched the two, git added the starter's changed file at the starter's own path, under `src/StarterApp.Api/` and `tests/StarterApp.Tests/`. Those folders have no project file in a derived project, so the six files were compiled by nothing: the build and every test passed with them in the tree, and a test file among them checked nothing. They were found by reading the merge, not by any check.

## What was wrong

Nothing looked for a source file outside every project. `HousekeepingConventionTests.SourceFiles_MustBelongToAProject` now fails for any `.cs` file under `src/`, `tests/` or `dev/` with no project file in its folder or a folder above it, and names each one. It passes here, and failed when a file was added under a new `tests/OtherApp.Tests/` folder and then removed. A derived project gets the test with its next merge of the starter, and the test then fails on that same merge if the merge left such a file.
