# The AppHost is a plain SDK project on Aspire 17, and it adds projects by path

- **Date:** 2026-12-11
- **Decided by:** the owner, on 11 December 2026
- **Status:** Accepted

Aspire moves from 13.6.5 to 17.0.1, in the same run that found it out of support and not after a quieter moment. The AppHost project uses `Microsoft.NET.Sdk` with the `Aspire.Hosting.AppHost` and `Aspire.Hosting.Dotnet` packages, and `Program.cs` adds the API and the migrator with `AddDotnetProject(name, path)`. It has no `Aspire.AppHost.Sdk` and no `ProjectReference`.

Chosen against staying on 13.6 until the derived projects had caught up, and against keeping `Aspire.AppHost.Sdk` with its obsolete warning silenced (`SuppressAspireAppHostSdkObsoleteWarning`).

Why. Microsoft supports only the latest Aspire release: 13.6 left support on 18 November 2026 and the supported line is 17.0 (https://aspire.dev/support/, read 11 December 2026). In 17 the AppHost SDK is obsolete (ASPIRE012) and `AddProject<TProject>` is an error under this repository's warnings-as-errors, so the plain SDK shape is the one that builds without a suppression.

`HousekeepingConventionTests.AspireHostingPackages_MustShareOneVersion_AndTheAppHostUsesThePlainSdk` holds it.

**Re-add trigger:** None. A later Aspire that changes the AppHost's shape again is a new decision.
