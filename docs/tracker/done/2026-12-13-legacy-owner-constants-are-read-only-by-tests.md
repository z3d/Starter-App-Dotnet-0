# Two constants in the shared kernel named "legacy" are read only by tests

- **Found:** 2026-12-13
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-13

`OwnershipDefaults.LegacyOwnerSubject` and `OwnershipDefaults.LegacyTenantId` in `src/StarterApp.SharedKernel/Abstractions/OwnershipDefaults.cs` have one reader in production code, `Order.Reconstitute`, which is test-only rehydration. Every other reader is a test fixture (`tests/StarterApp.Tests/TestOwnerOnlyPolicy.cs`, `tests/StarterApp.Tests/TestBuilders/TestEntities.cs`, `tests/StarterApp.Tests/Domain/ProductTests.cs`). The entry first said no migration script uses either value. That was wrong: the search was for the constants' names, not their values. `0001_CreatePostgresSchema.sql` gave the three sample tables the column defaults 'legacy-owner' and 'legacy-tenant', and `0004_DropLegacyOwnershipDefaults.sql` dropped them, so a database that took rows between the two scripts may hold those values. No production code compares a row with either constant, so the constants were not what handled such rows. The name says they stand for rows from before ownership existed, and the template has never shipped such rows.

Confirmed by searching `src` and `tests` for both names on 2026-12-13. Not confirmed: whether a derived project reads them in production code. The fix is to move the two values into the tests and give `Order.Reconstitute` the owner and tenant as arguments, by `.claude/skills/removal-on-merit/SKILL.md` (production code that only tests read moves into the tests).

## What was wrong

Two values that only tests read sat in the shared kernel under a name that made them look like handling for old rows. They are now `TestOwnership.OwnerSubject` and `TestOwnership.TenantId` in `tests/StarterApp.Tests/TestOwnership.cs`, and `Order.Reconstitute` takes the owner and the tenant as arguments. No test was removed or weakened; the build failed on every old reader until each was moved.

```text
Removed: OwnershipDefaults.LegacyOwnerSubject and OwnershipDefaults.LegacyTenantId
Scenario: none in production; Order.Reconstitute, which DomainConventionTests holds to test-only use, was their one reader outside the tests
Behaviour now: a test names its owner and tenant; a row that still holds 'legacy-owner' from before script 0004 is read as any other row, as it was before
Evidence: git grep for both names and both values across src and tests; ProductionCode_MustNotCallReconstitute
```
