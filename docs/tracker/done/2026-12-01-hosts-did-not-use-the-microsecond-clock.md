# The API and the worker still ran on the system clock after the microsecond clock was registered

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

Found in a review of `a627f4e`, which registered `DatabasePrecisionTimeProvider` so that a time taken from the clock is already a whole microsecond, as PostgreSQL stores it. All three registrations were `TryAddSingleton<TimeProvider>`. Both hosts call `AddServiceDefaults()` first, and by the time it returns a `TimeProvider` is already registered that resolves to `TimeProvider.System`, so each later `TryAdd` was skipped. Confirmed by building a host through `AddServiceDefaults()` and `AddPayloadCapture()` and listing the registrations: one, the system clock. On Linux the defect the commit set out to fix was therefore still there: a response built from an entity and the same row read back could differ in the last digit.

The test `TheApplicationsClock_IsTheMicrosecondOne` passed because it used an empty `ServiceCollection`, where `TryAdd` wins.

## What was wrong

`AddServiceDefaults()` now replaces the `TimeProvider` registration with the microsecond clock after its other registrations, so every host that takes the service defaults gets it. The `TryAdd` registrations stay for a host or test that does not. `DatabasePrecisionTimeProviderTests.AHostWithTheServiceDefaults_UsesTheMicrosecondClock` builds a host the way `Program.cs` does and fails without the replacement. A test that registers its own clock afterwards still gets its own.
