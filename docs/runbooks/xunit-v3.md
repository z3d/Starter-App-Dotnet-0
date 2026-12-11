# Taking xUnit v3 into a derived project

For a project merging the starter change of 11 December 2026 (`docs/decisions/2026-12-11-tests-run-on-xunit-v3.md`). The merge brings the packages, the starter's own tests and the `.editorconfig` lines; a test the product wrote itself stops compiling until it makes the changes below. The commands that run the tests do not change: `dotnet test` still runs them under VSTest, so `dotnet test --filter "Category!=Integration"`, `--filter "FullyQualifiedName~X"` and the CI shards take the same arguments. Stryker changes runner: `tests/mutation/run-mutation.sh` passes `--test-runner mtp`.

## What it brings

- **The packages.** `xunit` 2.9.3 becomes `xunit.v3` 4.0.4, `xunit.runner.visualstudio` goes to 4.0.2, `FsCheck.Xunit` becomes `FsCheck.Xunit.v3`, and `Serilog.Sinks.XUnit` is removed for `TestOutputSink` in `tests/StarterApp.Tests`. `Microsoft.NET.Test.Sdk` and `coverlet.collector` stay.
- **Each test project is an executable** (`<OutputType>Exe</OutputType>`) **that tells the SDK it is not a Microsoft Testing Platform application** (`<IsTestingPlatformApplication>false</IsTestingPlatformApplication>`), so `dotnet test` keeps VSTest on the .NET 10 SDK.
- **Stryker on its MTP runner.** Under VSTest, Stryker.NET 5.1.0 finds no xUnit v3 test; `--test-runner mtp` finds them and applies `--test-case-filter` itself (`FullyQualifiedName`, `Name`, `DisplayName` and `ClassName` only, no traits).
- **Two analyzer lines in `.editorconfig`.** `xUnit1051` (pass `TestContext.Current.CancellationToken`) is a suggestion in both test projects, and `CA1816` is off in `StarterApp.Tests`.

## What the product must do

1. **Rename the packages in its own projects.** In every test project of its own, and in `Directory.Packages.props` if it added one: `<PackageReference Include="xunit" />` becomes `<PackageReference Include="xunit.v3" />`, `FsCheck.Xunit` becomes `FsCheck.Xunit.v3`, `Serilog.Sinks.XUnit` is removed, and `<OutputType>Exe</OutputType>` and `<IsTestingPlatformApplication>false</IsTestingPlatformApplication>` go in its first `PropertyGroup`. Without the second, `dotnet test` on the .NET 10 SDK stops with "Testing with VSTest target is no longer supported by Microsoft.Testing.Platform". Then `dotnet restore --force-evaluate` and commit the lock files.
2. **`IAsyncLifetime` returns `ValueTask`.** Each member changes its return type, and a body that returned a task changes with it (`grep -rln IAsyncLifetime tests`):

   | Before | After |
   |---|---|
   | `public async Task InitializeAsync()` | `public async ValueTask InitializeAsync()` |
   | `public async Task DisposeAsync()` | `public async ValueTask DisposeAsync()` |
   | `public Task DisposeAsync() => Task.CompletedTask;` | `public ValueTask DisposeAsync() => ValueTask.CompletedTask;` |
   | `public Task InitializeAsync() => _fixture.ResetDatabaseAsync();` | `public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());` |
   | `public Task DisposeAsync() { return Task.CompletedTask; }` | `public ValueTask DisposeAsync() { return ValueTask.CompletedTask; }` |
   | `Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();` beside a `ValueTask DisposeAsync()` | removed: `IAsyncLifetime` now derives from `IAsyncDisposable`, which that method already is |

   In the starter: 63 members in 31 files, and the bridge in `ApiTestFixture`. A class that is both `IAsyncDisposable` and `IDisposable` now gets only `DisposeAsync`: move anything its `Dispose` did that `DisposeAsync` does not.
3. **`ITestOutputHelper` is in `Xunit`.** Remove `using Xunit.Abstractions;` and `global using Xunit.Abstractions;`; nothing replaces them.
4. **A Serilog logger that wrote to the test output.** `.WriteTo.TestOutput(output)` becomes `.WriteTo.Sink(new TestOutputSink(output))`; `TestLoggerConfiguration.ConfigureTestLogging(output)` already does.
5. **FsCheck.** `using FsCheck.Xunit;` and `[Property]` stay as they are; only the package changes. A test that loads the attribute by name (`Type.GetType("FsCheck.Xunit.PropertyAttribute, FsCheck.Xunit")`) now gets `null` and checks nothing, with no error: use `typeof(FsCheck.Xunit.PropertyAttribute)`, as the starter's `NamingConventionTests` now does.
6. **An attribute that extends `FactAttribute` or `TheoryAttribute` takes the source information** (`xUnit3003`, an error):

   | Before | After |
   |---|---|
   | `public MyFactAttribute()` | `public MyFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)`<br>`    : base(sourceFilePath, sourceLineNumber)` |

   `using System.Runtime.CompilerServices;` where it is not global. Setting `Skip` in the constructor still works. In the starter: `AspireFactAttribute`, `DerivedProjectFactAttribute`, `RenamedProjectFactAttribute`.
7. **Anything that drives xUnit's own discovery or runner.** The 2.x `XunitTestFrameworkDiscoverer`, `Reflector`, `IMessageSink`, `ITestCaseDiscoveryMessage`, `ISourceInformationProvider` and `LongLivedMarshalByRefObject` are gone. Discover with `((Xunit.v3.ITestFramework)new Xunit.v3.XunitTestFramework()).GetDiscoverer(assembly).Find(callback, options)`; each `IXunitTestCase` gives `TestClass.Class`, `TestClass.TestClassName`, `TestMethod.MethodName`, `TestCollection.CollectionDefinition` and `Traits` (now `IReadOnlyDictionary<string, IReadOnlyCollection<string>>`). `TestSplitConventionTests.Discover` is the worked example. Other renames are in xUnit's guide, https://xunit.net/docs/getting-started/v3/migration.
8. **`async void` tests fail.** Make them `async Task`.
9. **Its own Stryker calls.** A script or workflow of its own that runs `dotnet stryker` adds `--test-runner mtp`, and a `--test-case-filter` there names tests by `FullyQualifiedName` or `ClassName`, never by trait.
10. **Leave `xUnit1051` a suggestion** until the product has passed `TestContext.Current.CancellationToken` everywhere it is asked for; then it may make it an error in its own `.editorconfig`.

## What behaves differently

- **A collection whose every fact is skipped builds no fixture.** Under 2.x it did. `AspireE2EFixture` keeps its own opt-in check for a collection that also holds facts that are not skipped.
- **A `[Trait]` on a collection definition reaches its tests,** and `--filter "Category!=Integration"` leaves them out (seen in a scratch project). The starter still tags each class.
- **New for a test author:** `Assert.Skip("why")` inside a test, `[Fact(SkipUnless = nameof(Flag))]`, and `TestContext.Current` (the test's cancellation token, its output, its attachments).

## Proof before the push

`dotnet build` with no errors. The same totals as before the merge for `dotnet test --filter "Category!=Integration"` and the full run: each test project's passed and skipped counts, compared line for line, with any difference named. `TestSplitConventionTests` and `HookScriptTests` green, and `.githooks/doc-checks` runs its tests. `tests/mutation/run-mutation.sh` prints "Number of tests found" above zero and a score in line with the last run before the merge; a score near zero with every mutant surviving means the tests are found but not run against the mutants.
