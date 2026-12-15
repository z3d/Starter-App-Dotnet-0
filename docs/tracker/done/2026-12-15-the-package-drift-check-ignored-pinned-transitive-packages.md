# The package drift check ignored pins on packages nothing references directly

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. `Directory.Packages.props` sets `CentralPackageTransitivePinningEnabled`, so a `PackageVersion` also fixes the version of a package no project references directly, and nothing else ever raises it. `scripts/dependencies/check-package-drift.py` read only `topLevelPackages` from `dotnet list package`, so such a pin could fall behind, miss a major or be deprecated without the weekly check saying so. The script now passes `--include-transitive` and checks a transitive package when the props file pins it; one with no pin still moves with the package that brings it. `PackageDriftScriptTests.APackageNothingReferencesDirectly_IsChecked_WhenItsVersionIsPinned_AndOnlyThen` failed before the fix.

Run on 15 December 2026 it named two pins: SSH.NET 2026.0.0 behind 2026.0.1, and MessagePack 2.5.307 with 4.1.1 out. Neither pin was still doing anything. Testcontainers 4.17.0 asks for SSH.NET 2026.0.0 itself, the version with the fix the pin was for, and StreamJsonRpc 2.25.29 (through Aspire.Hosting 17.0.1) asks for MessagePack 2.5.307 itself. Each pin's comment said to remove it when that happened, so both were removed instead of raised or ignored: the lock files resolve the same two versions as before, and the restore reports no advisory. The pin on Microsoft.Bcl.Cryptography stays; its newer major is .NET 11, which the check does not offer.
