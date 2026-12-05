# The end-to-end fixture waits forever when a resource the API waits for never turns healthy

- **Found:** 2026-12-05
- **Who can move it:** an agent working on `tests/StarterApp.AppHost.Tests`
- **Waits on:** nothing

Seen on 4 December 2026 running `STARTERAPP_ASPIRE_TESTS=true dotnet test tests/StarterApp.AppHost.Tests` on a branch whose rename had pointed Keycloak's own health check (`.WithHttpHealthCheck("/health/ready", endpointName: "management")` in `dev/StarterApp.AppHost/Program.cs`) at `/health/readiness`, which Keycloak answers with 404. Keycloak never turned healthy, the API, which waits for it, never started, and the run sat for more than an hour with no failure and no output; the AppHost log showed only `keycloak_management_/health/readiness_200_check ... returned 404 NotFound` repeating. `ApiBootTimeout` (5 minutes) did not end it, so the wait that hangs is before `WaitForHttpOkAsync`, most likely in `App.StartAsync` or the first resource wait. Nothing else ran on the machine apart from one other worktree's idle containers.

The cause of the bad health check is fixed on that branch. Still open: the fixture should fail within its own time budget, naming the resource that never turned healthy, instead of hanging. Unconfirmed: which call blocks.

6 December 2026: `AspireE2EFixture` now runs `App.StartAsync` and the API's readiness wait under one 12-minute deadline and, when it passes, throws a `TimeoutException` listing every resource's state, health and exit code, whichever call blocks (ported from a product built from this template, where it ended the same kind of hang). Not yet seen working: no Aspire run has reproduced the hang with it in place. The entry moves to `done` when one does, for example with Keycloak's health check pointed at a path it answers with 404.
