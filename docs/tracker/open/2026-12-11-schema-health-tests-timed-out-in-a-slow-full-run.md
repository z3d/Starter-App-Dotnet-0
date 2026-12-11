# Two schema health check tests timed out opening a connection in a full run that took 36 minutes

- **Found:** 2026-12-11
- **Who can move it:** an agent
- **Waits on:** a second failure of either test, or several quiet full runs without one

In a full `dotnet test tests/StarterApp.Tests` run on a work Mac shared with other agents' builds and test stacks, on branch `relook-teaching`, `DatabaseSchemaHealthCheckTests.ADatabaseAtOrAheadOfTheBuild_IsReady(ahead: False)` and `DatabaseSchemaHealthCheckTests.ADatabaseBehindTheBuild_IsNotReady` failed with `Npgsql.NpgsqlException : The operation has timed out` (a `System.TimeoutException` inside), after 16 and 7 seconds. The whole run took 36 minutes against a usual run of a few, with Podman's virtual machine and other sessions busy throughout.

Rerun alone, and again beside `BillingModuleTests` and `TenantRowSecurityTests` on the same shared fixture, both passed. The cause is unconfirmed: load is the likely one, but the failure was not reproduced, so it is not proven.
