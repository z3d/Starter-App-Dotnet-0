# Convention Tests

Architectural convention tests using [Best.Conventional](https://github.com/andrewabest/Conventional) plus a few targeted reflection/source scanners. These tests encode mechanical rules that should fail fast when future changes drift from the template's intended shape.

## File Structure

| File | Purpose |
|------|---------|
| `ApiConventionTests.cs` | Endpoint/validator/handler dependency boundaries; DTO/read-model/response serializability; materialized response collections; every POST takes an `Idempotency-Key` or is in `PostsWithoutAKey` with what doing it twice comes to |
| `AuditTimestampConventionTests.cs` | Every aggregate carries a non-nullable `DateCreated`/`LastUpdated` pair, mapped by EF and declared as `timestamptz NOT NULL` in a migration |
| `CachingConventionTests.cs` | `ICacheable` key/duration rules, deterministic same-id keys, different-id collision prevention, by-id-only caching, and mutation invalidation coverage |
| `ConventionTestBase.cs` | Shared production assembly refs and compiler-generated type filtering |
| `CqrsConventionTests.cs` | CQRS data-access separation, command/query handler wiring, validator coverage, marker/request interface pairing, and every query handler's SQL filtering each owned table (read from the migrations) by the caller's subject |
| `DerivationConventionTests.cs` | Passes in the template; in a derived project, fails from the first `Application/Modules` type until the sample domain and any `ICacheable`/owner-scoping marker no module implements are removed. Also holds `[TemplateOnlyFact]`, the mirror of `[DerivedProjectFact]`, for proofs over the sample that a derived project skips |
| `DapperConventionTests.cs` | SQL literal inspection for `SELECT *` prevention and Dapper retry-policy usage |
| `ErrorBodyConventionTests.cs` | No `BadRequest`/`NotFound`/`Conflict`/`UnprocessableEntity` result carries a body of its own: an empty one becomes a problem through `UseStatusCodePages`, and detail goes through `Results.Problem` or `Results.ValidationProblem` |
| `DomainConventionTests.cs` | Domain encapsulation, constructors, value-object equality, async safety, `DateTimeOffset` property types, aggregate creation-event rules |
| `FinalStatusConventionTests.cs` | Every `IStatusTransitions<TStatus>` aggregate allows no transition out of a status its `IsFinal` names, itself included; tries every pair, so a table and a predicate are swept alike |
| `HousekeepingConventionTests.cs` | GlobalUsings reuse; no direct `bin`/`obj` project references; no regions/XML docs/historical workaround comments or commented-out code in production code; no `#pragma warning disable` or `SuppressMessage` in production code; no `IsRelational(` or `IsInMemory(` branch on the database provider in production code; no `Enum.TryParse` or `Enum.Parse` in production code outside `EnumNamesMiddleware` (read an enum from text with `EnumName.Read`, `EnumName.ReadExact` or `EnumName.TryReadExact`, or `EnumNamesMiddleware.TryReadName`) |
| `LimitConventionTests.cs` | Every domain limit on time or money (a span, a time of day, an amount, a number named by its unit) is named in a property under `Fuzzing/`, or in `LimitsNotFuzzed` with the reason |
| `MigrationCompatibilityConventionTests.cs` | From script 0010, every migration is named `Expand` or `Contract`; an Expand script contains nothing the previous build cannot run against, and a Contract script names the earlier Expand script it completes |
| `MutationScopeConventionTests.cs` | The shared kernel, each Domain project and each module with a `Domain` folder is in the weekly mutation run (`tests/mutation/run-mutation.sh`), or in `ModulesNotMutated` with the reason |
| `NamingConventionTests.cs` | Naming suffixes plus namespace locality for commands, queries, validators, handlers, DTOs, and read models |
| `OutboundClientConventionTests.cs` | Every `AddHttpClient` and `CreateClient` names its client by a `HttpClientName` constant, no two constants share a name, and every declared client has its case in `OutboundHost.Clients`, which `Infrastructure/Outbound/OutboundClientIsolationTests` and `OutboundClientResilienceTests` run over |
| `PersistenceConventionTests.cs` | Entity registration, value-object mapping, enum string conversions, DbContext state, collection setters, migration script safety and embedding |
| `RecordFolderConventionTests.cs` | Every file in `docs/decisions/`, `docs/tracker/open/` and `docs/tracker/done/` is named `YYYY-MM-DD-short-topic.md` and carries its header lines; a `Superseded by` or `Replaces` names a file that exists; a done entry has its `Done` line and "What was wrong"; frozen `docs/DECISIONS.md` and `docs/ARCHITECTURE_REVIEW.md` gain no `## ` section |
| `ScriptModeConventionTests.cs` | Every script a workflow under `.github/` runs by its path, and every file in `.githooks/`, is executable in git, so no step ends with "Permission denied" before it checks anything |
| `StackScriptConventionTests.cs` | Every `dotnet run` in a shell script takes `--no-build` and comes after a `dotnet build` of the same project, so a stack script never compiles inside a readiness wait |
| `TestSplitConventionTests.cs` | Every test on the shared database and web host (`ApiTestFixture`, `TestDatabaseFixture`: by collection, class fixture or constructor) carries `[Trait("Category", "Integration")]`, so the fast filter in `ci.yml` and the pre-commit hook leaves it out; every test runs in that fast step or in exactly one `integration` shard of `ci.yml`. Runs the filters as read from those files over what xUnit discovers |
| `TenantRowSecurityRules.cs`, `TenantRowSecurityRulesTests.cs` | The rules `Integration/TenantRowSecurityTests` applies to the live catalog: every table with a `tenant_id` has an enabled, forced tenant policy on `USING` and `WITH CHECK`; every other table and every extra policy is listed with a reason; a stale entry fails. Each rule shown failing on a made-up violation |
| `MigrationColumns.cs` | Which tables the migration scripts give a column, for `QueryHandlers_FilterEveryOwnedTableByTheCallersSubject` |
| `EnumColumnsHeldNarrower.cs` | Text columns whose CHECK allows only some of their enum's names on purpose, for `EnumColumnConstraintTests` |
| `TypeExtensions.cs` | Open-generic type discovery helper from the Conventional.Samples pattern |

AppHost-specific conventions live in `tests/StarterApp.AppHost.Tests`:

| File | Purpose |
|------|---------|
| `ServiceBusTopologyConventionTests.cs` | AppHost subscription filters, domain event contracts, and Azure Functions trigger wiring stay aligned |
| `FunctionsHostConfigConventionTests.cs` | `host.json` retry/lock-renewal budget, `%Section:Key%` trigger settings (never `__`), and every timer schedule setting has a default in the Functions Dockerfile, `local.settings.json` and the AppHost |
| `PayloadCaptureConventionTests.cs` | Every Service Bus-triggered function captures its inbound payload and processes through `IMessageInbox` |
| `WorkerLayoutConventionTests.cs` | The worker's files sit in folders named after the module they serve, `Housekeeping` or `Infrastructure` (only `Program.cs` at its root), under the project's one namespace |

## Core Rules

**Naming and locality**
- Endpoint definitions end with `Endpoints`
- DTOs/read models end with `Dto`/`ReadModel` and live in their expected namespaces
- Commands, queries, validators, and handlers live in mechanically discoverable namespaces
- Test classes end with `Tests` or `Test`

**CQRS**
- Command handlers use EF Core, not `IDbConnection`
- Query handlers use Dapper/`IDbConnection`, not `ApplicationDbContext`
- Every command/query has a handler and validator
- Commands and queries implement both mediator request interfaces and local marker interfaces

**Caching**
- Only by-id queries implement `ICacheable`; list and paged queries are not cached
- Non-create command handlers for cacheable entities inject `ICacheInvalidator`
- Cache keys are non-empty, deterministic for the same identity, and vary by identity

**API contracts**
- DTOs, read models, and response envelopes have public parameterless constructors
- Contract properties have public setters for serialization/model binding
- Contract collection properties are materialized, concrete collections such as `List<T>`
- DTOs/read models have no behavior

**Persistence**
- Domain entities are registered in `ApplicationDbContext`
- Value objects are not registered as `DbSet`
- Domain enum properties use EF string conversion
- Migration scripts are numbered, embedded resources, and name constraints explicitly
- From script 0010, a migration is one phase of an expand/contract change and says which in its name; an Expand script never drops, renames, retypes or constrains what the previous build still uses

**Safety and housekeeping**
- Async methods end with `Async`; no `async void`
- Production code never reads the clock; `BannedSymbols.txt` bans `DateTime`/`DateTimeOffset` `Now`, `UtcNow` and `Today` (RS0030) and `TimeProvider` is injected instead
- Project files do not reference build-output artifacts from `bin`/`obj`
- Production app code does not use regions, XML documentation comments, or historical workaround comments
- Source files do not repeat namespaces already imported by their project `GlobalUsings.cs`
- Convention tests add shared imports to `tests/StarterApp.Tests/GlobalUsings.cs`, not per-file using directives

## Adding a New Convention

1. Put deterministic "must always" rules in `Conventions/`.
2. Use `Convention.*` built-ins where possible.
3. Extend `ConventionSpecification` for structural checks not covered by Best.Conventional.
4. Always end with `.WithFailureAssertion(Assert.Fail)` for Best.Conventional checks.
5. Keep advisory similarity/drift checks in `Consistency/`, not here.

```csharp
[Fact]
public void MyTypes_MustFollowRule()
{
    var types = HostAssembly.GetTypes()
        .Where(t => t.IsClass && !t.IsAbstract && !IsCompilerGenerated(t));

    types
        .MustConformTo(Convention.SomeBuiltInConvention)
        .WithFailureAssertion(Assert.Fail);
}
```

## Running

```bash
dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --filter "FullyQualifiedName~Convention"
dotnet test tests/StarterApp.AppHost.Tests/StarterApp.AppHost.Tests.csproj --filter "FullyQualifiedName~Convention"
```
