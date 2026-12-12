# Two constants in the shared kernel named "legacy" are read only by tests

- **Found:** 2026-12-13
- **Who can move it:** an agent
- **Waits on:** nothing

`OwnershipDefaults.LegacyOwnerSubject` and `OwnershipDefaults.LegacyTenantId` in `src/StarterApp.SharedKernel/Abstractions/OwnershipDefaults.cs` have one reader in production code, `Order.Reconstitute`, which is test-only rehydration. Every other reader is a test fixture (`tests/StarterApp.Tests/TestOwnerOnlyPolicy.cs`, `tests/StarterApp.Tests/TestBuilders/TestEntities.cs`, `tests/StarterApp.Tests/Domain/ProductTests.cs`). No migration script uses either value as a column default, so no stored row carries them. The name says they stand for rows from before ownership existed, and the template has never shipped such rows.

Confirmed by searching `src` and `tests` for both names on 2026-12-13. Not confirmed: whether a derived project reads them in production code. The fix is to move the two values into the tests and give `Order.Reconstitute` the owner and tenant as arguments, by `.claude/skills/removal-on-merit/SKILL.md` (production code that only tests read moves into the tests).
