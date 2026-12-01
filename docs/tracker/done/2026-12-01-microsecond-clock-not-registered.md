# The API and the worker resolved the system clock, not the microsecond one

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

Both hosts resolved `SystemTimeProvider` for `TimeProvider`, so the microsecond clock added for PostgreSQL's precision never took effect outside the registration tests. Confirmed by tests that register services the way each `Program.cs` does.

## What was wrong

`DatabasePrecisionTimeProvider` was registered with `TryAdd`, but `AddServiceDiscovery` (inside `AddServiceDefaults`) and `AddAuthentication` register the system `TimeProvider` first, so the `TryAdd` never applied. `AddServiceDefaults` now removes every `TimeProvider` registered so far and adds the precision clock; later framework registrations only `TryAdd`, so they keep it. `TheApiHost_ResolvesTheMicrosecondClock` and `TheWorkerHost_ResolvesTheMicrosecondClock` in `DatabasePrecisionTimeProviderTests` failed with `SystemTimeProvider` before the fix. Fixed in commit 108bdc1.
