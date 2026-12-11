# Module Exemplar

The template has no module, so the pinned module is a synthetic one in the test project: `Billing`, under `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/`. It is compiled with the tests and `ModuleRuleProofTests` holds it to every rule in `ModuleConventionTests`, so it cannot drift from the rules, and it uses none of the template's sample types, so it stays valid after the sample is pruned. In a derived project the module lives under `src/<App>.Application/Modules/<Name>/` with the same parts; how to write one is in `.claude/skills/module-authoring/SKILL.md`.

## The files

| Part | File | What it shows |
|---|---|---|
| Contract interface | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/Contracts/IInvoiceReads.cs` | The read another module calls instead of touching the module's tables |
| Contract record | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/Contracts/InvoiceSummary.cs` | An immutable positional record, the shape a contract type takes |
| Contract event | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/Contracts/InvoiceIssuedDomainEvent.cs` | The domain event as the wire contract, get-only, with its `Contract` name |
| Entity | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/Domain/Invoice.cs` | An aggregate that mints a version 7 Guid in its constructor and raises its creation event from `RecordCreation` |
| Command handler | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/Application/IssueInvoiceCommand.cs` | The command and its handler in one file: build the aggregate, one save, log, return the contract record |
| Contract implementation | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/Application/InvoiceReads.cs` | A Dapper read over the module's own schema through `PostgresRetryPolicy` |
| DbContext and schema | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/Data/BillingDbContext.cs` | `HasDefaultSchema`, a sweep filtered to the module's configurations, and the platform outbox mapped in `public` |
| EF configuration | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/Data/Configurations/InvoiceConfiguration.cs` | `tenant_id` with its index, the `Money` value object owned, `xmin` as the row version |
| Registration | `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/BillingModule.cs` | `AddBillingModule`: the DbContext on the process data source with the tenant and outbox interceptors, and the contract implementation |
| Registry row | `tests/StarterApp.Tests/SyntheticModules/SyntheticModuleMap.cs` | The row a derived project adds to `ModuleRegistry.Modules` for each module |

## What a real module adds

The synthetic module has no migration and no endpoint, because the template's migrations and API are real and the synthetic code is not run against them. A real module also has the Expand migration that creates its schema and tables with their tenant policies (`.claude/rules/backend.md`), a validator for each command and query, and its endpoints in `src/<App>.Api/Modules/<Name>/`.
