# Module Exemplar

The template has no module, so the pinned module is a synthetic one in the test project: `Billing`, under `tests/StarterApp.Tests/SyntheticModules/Modules/Billing/`. It is compiled with the tests and `ModuleRuleProofTests` holds it to every rule in `ModuleConventionTests`, so it cannot drift from the rules; `BillingModuleTests` runs it against PostgreSQL; and it uses none of the template's sample types, so it stays valid after the sample is pruned. In a derived project the module lives under `src/<App>.Application/Modules/<Name>/` with the same parts; how to write one is in `.claude/skills/module-authoring/SKILL.md`.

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
| Migration script | `tests/StarterApp.Tests/SyntheticModules/Scripts/Expand_CreateBillingSchema.sql` | The Expand script that creates the schema and its table: `tenant_id`, the `tenant_isolation_invoices` policy, `ENABLE` and `FORCE ROW LEVEL SECURITY`, and no grant, because the migrator's role setup grants the API every table in every schema after the scripts run |
| Tests that run it | `tests/StarterApp.Tests/Integration/BillingModuleTests.cs` | The script and the role setup on the shared PostgreSQL fixture, then `AddBillingModule` on the API's login: the invoice lands in `billing.invoices` and its event in `public.outbox_messages` in one save, another tenant reads neither through `IInvoiceReads` nor the DbContext, a save refused at commit leaves neither row, and the table passes the tenant catalog and grant rules |

## Its tenancy and platform lines

The module assumes the template's own base types in a few places, kept there so a project with its own module base adapts it once: the string `TenantId` on `Invoice` and its event, the `tenant_id` mapping in `InvoiceConfiguration`, the handler's `ICurrentUser.TenantId`, the outbox mapping in `BillingDbContext` and the interceptors in `BillingModule`. Everything else is the shape every module keeps. The derivation skill says how a project keeps that adaptation through later merges.

## What a real module adds

The module's files name every type the test project's global usings would otherwise supply, so they compile unchanged under `src/<App>.Application/Modules/<Name>/` once the namespace is changed. In a derived project the script goes in `src/<App>.DbMigrator/Scripts/` with the next number (`NNNN_Expand_CreateBillingSchema.sql`) and its line in `src/<App>.DbMigrator/Scripts/applied.sha256`; the test project keeps it under `tests/StarterApp.Tests/SyntheticModules/Scripts/` and `BillingModuleTests` runs it itself and drops the schema after each test, so the migration journal and the other tests never see it. A real module also has a validator for each command and query, and its endpoints in `src/<App>.Api/Modules/<Name>/`.
