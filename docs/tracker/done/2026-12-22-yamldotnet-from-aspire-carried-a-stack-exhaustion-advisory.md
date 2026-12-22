# YamlDotNet 18.1.0, which Aspire brings in, carried a stack exhaustion advisory and failed every restore

- **Found:** 2026-12-22
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-22

GHSA-r5w3-c3gf-w53h (high) reached the NuGet advisory feed on 22 December 2026. It covers YamlDotNet before 18.1.2: hashing a deeply nested YAML node recurses without a limit and can exhaust the stack. Aspire.Hosting 17.0.2 and the Aspire packages built on it ask for YamlDotNet 18.1.0, so the lock files of `dev/StarterApp.AppHost` and `tests/StarterApp.AppHost.Tests` resolved it, and NuGet's audit failed `dotnet restore` with NU1903 under warnings-as-errors. No other project takes it.

## What was wrong

The vulnerable version came in transitively, so no project's reference could raise it. `Directory.Packages.props` pins YamlDotNet to the fixed 18.1.2 beside the other transitive pin, with a comment naming the advisory and when to remove it (once Aspire's own floor moves past it); `CentralPackageTransitivePinningEnabled` makes the pin apply to both AppHost projects. The lock files were regenerated with `dotnet restore --force-evaluate`. Before the pin the restore failed with NU1903; after it the restore passes and `dotnet list package --vulnerable --include-transitive` names nothing.
