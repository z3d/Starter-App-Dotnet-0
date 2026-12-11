# The tests run on xUnit v3 4.0.4: `dotnet test` stays on VSTest, Stryker runs them on Microsoft Testing Platform

- **Date:** 2026-12-11
- **Decided by:** the owner, on 11 December 2026
- **Status:** Accepted

The owner asked for the dependency findings of the review to be fixed, and xUnit was one of them: NuGet marks `xunit` 2.9.3 as Legacy, no longer maintained. Both test projects now reference `xunit.v3` 4.0.4 and set `<IsTestingPlatformApplication>false</IsTestingPlatformApplication>`, so `dotnet test` keeps running them under VSTest through `xunit.runner.visualstudio` (3.1.5 to 4.0.2) and `Microsoft.NET.Test.Sdk`, with every `--filter` as it was. `tests/mutation/run-mutation.sh` runs Stryker with `--test-runner mtp`.

Each half has a reason, both seen on 11 December 2026:

- **`dotnet test` stays on VSTest.** `xunit.v3` 4.x makes a test project a Microsoft Testing Platform (MTP) application, and on the .NET 10 SDK `dotnet test` then stops with "Testing with VSTest target is no longer supported by Microsoft.Testing.Platform on .NET 10 SDK and later" until `global.json` moves the whole repository to the MTP mode of `dotnet test`. That mode replaces the VSTest `--filter` grammar with xUnit's own switches (`--filter-trait`, `--filter-class`), and with it every filter the hooks, the CI shards and the documentation use, `TestSplitConventionTests`' reading of them, and `coverlet.collector`. `IsTestingPlatformApplication` false is the property that error checks; with it, `dotnet test` takes the VSTest route again.
- **Stryker uses its MTP runner.** Under VSTest, Stryker.NET 5.1.0 found no tests in the xUnit v3 project ("Number of tests found: 0"), and its maintainers record that VSTest coverage and mutant activation do not work with xUnit v3 and will not be fixed (stryker-net issue 3920). Its MTP runner launches the test executable itself and applies `--test-case-filter` on its own side, `FullyQualifiedName~` included; the executable still speaks MTP with the property off. Its first run found 260 tests under the script's filter and scored `StarterApp.Domain` 90%, as before, and `StarterApp.SharedKernel` 95% against 100%: three mutants it reports as survived are killed by the tests when made by hand (`docs/tracker/open/2026-12-11-stryker-mtp-reports-killable-currency-mutants-as-survived.md`).

Chosen against `xunit.v3.mtp-off`, the package that leaves MTP out: `dotnet test` works with it, but Stryker then has no runner that finds the tests. And against moving `dotnet test` to MTP now, which rewrites every filter in the repository and drops the coverage collector in the same change as the framework.

## What moved

| Before | After |
|---|---|
| `xunit` 2.9.3 | `xunit.v3` 4.0.4 |
| `xunit.runner.visualstudio` 3.1.5 | `xunit.runner.visualstudio` 4.0.2 |
| `FsCheck.Xunit` 3.6.0 | `FsCheck.Xunit.v3` 3.6.0, FsCheck's own package for xUnit v3 |
| `Serilog.Sinks.XUnit` 3.0.19 | `TestOutputSink` in `tests/StarterApp.Tests`, fifteen lines |

`Serilog.Sinks.XUnit` has no xUnit v3 release from its author; its 3.x still depends on `xunit.abstractions`. `Serilog.Sinks.XUnit3` exists, from a different single author. Two unit-test classes write Serilog to the test output, so a sink of our own with the same output template is smaller than a new supplier. `coverlet.collector` and `Microsoft.NET.Test.Sdk` stay: both serve VSTest. The `xunit` line leaves `.package-drift-ignore`.

## What is different for someone writing a test

- A test project is an executable: `<OutputType>Exe</OutputType>`, and sets `<IsTestingPlatformApplication>false</IsTestingPlatformApplication>`. Without the property `dotnet test` refuses to run it.
- `IAsyncLifetime` derives from `IAsyncDisposable`, and `InitializeAsync` and `DisposeAsync` return `ValueTask`. A class that is both `IAsyncDisposable` and `IDisposable` gets only `DisposeAsync`. A collection fixture is disposed once, so `ApiTestFixture` no longer bridges `IAsyncLifetime.DisposeAsync` to its own.
- `ITestOutputHelper` is in `Xunit`; there is no `Xunit.Abstractions`.
- A class extending `FactAttribute` passes `[CallerFilePath]` and `[CallerLineNumber]` to the base (`xUnit3003`, an error here).
- A collection whose every fact is skipped no longer builds its fixture (2.x did; checked on 11 December 2026 by making `AspireE2EFixture` throw and running the AppHost tests without the opt-in). `AspireE2EFixture` keeps its opt-in check, which still matters when a fact in the collection is not skipped.
- A `[Trait]` on a collection definition now reaches its tests (seen in a scratch project). The starter still tags each class.
- `Assert.Skip`, `[Fact(SkipUnless = ...)]` and `TestContext.Current` are available. The starter's opt-in facts keep their constructor skip.
- `xUnit1051` asks for `TestContext.Current.CancellationToken` on every call that takes a token. It is a suggestion in both test projects' `.editorconfig` sections, not an error, so the merge does not stop a derived project's build on its own tests; 537 calls in the starter would change. `CA1816` is off in `StarterApp.Tests`, where a test class with a per-test reset is now `IAsyncDisposable` and has no finalizer to suppress.
- The FsCheck attribute lives in the assembly `FsCheck.Xunit.v3`. `NamingConventionTests` looked it up by its 2.x assembly name, which now finds nothing and would have checked no property-only class; it uses `typeof(FsCheck.Xunit.PropertyAttribute)`.
- `TestSplitConventionTests` discovers tests through `Xunit.v3.XunitTestFramework` instead of the 2.x `XunitTestFrameworkDiscoverer` and `Reflector`.

What a derived project changes in its own tests is listed in `docs/runbooks/xunit-v3.md`.

**Re-add trigger:** an SDK or xUnit release in which `IsTestingPlatformApplication` false no longer lets `dotnet test` take the VSTest route, or `xunit.runner.visualstudio` stops running v3 tests; or the repository moving `dotnet test` to Microsoft Testing Platform (then `global.json`'s test runner, the property removed, and every filter written in xUnit's own switches, in one change). `xUnit1051` returns to an error once the starter's own calls pass the test's token.
