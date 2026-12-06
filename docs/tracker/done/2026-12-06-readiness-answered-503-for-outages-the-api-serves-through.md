# Readiness answered 503 when Service Bus, the payload archive or Redis was down, outages the API serves through

- **Found:** 2026-12-06
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-06

A review on 6 December 2026 found that the API's `/health/readiness` answered 503 when Service Bus or the payload archive did not answer. A platform that routes on readiness then takes every replica out of rotation at once, for an outage the API serves through: events wait in the outbox, payload capture drops what it cannot write, and the request is served. Reading the checks for the fix found a third: Redis was registered to degrade and answered 503 as well. The worker's `/api/health/readiness` answered 503 for a subscription it could not read.

## What was wrong

`servicebus` and `payload-archive` were registered with no failure status, which means `Unhealthy`. `distributed-cache` was registered with `failureStatus: HealthStatus.Degraded`, but `DistributedCacheHealthCheck` returned `HealthCheckResult.Unhealthy(...)` itself, and a registration's failure status applies only to a check that throws; `DistributedCacheHealthCheckRegistrationTests` read the registration and never ran the check, so it passed. The two registrations now say `Degraded`, and the three checks return their registration's failure status. On the worker, `WorkerHealth` reports a subscription it cannot read as `degraded (...)`, and `HealthFunction` answers 503 only for an `unhealthy` check (the database, or no Service Bus setting at all), logging a Warning for a degraded one. The rule, what a 200 no longer says, and the rule for a stand-in provider are in `docs/decisions/2026-12-06-readiness-fails-only-on-the-database.md`.

`ReadinessStatusTests` holds it: `OnlyTheDatabaseAndItsSchema_FailReadiness` (each registration), `ADependencyTheApiServesWithout_AnswersOk_AndTheBodyNamesItDegraded` and `TheDatabaseOrItsSchemaFailing_AnswersServiceUnavailable` (the address itself, over the API's own registrations), and one test for each of the three checks that it reports what its registration says. `WorkerHealthTests` gains `ACheckThatDegrades_IsNamedDegraded_AndTheWorkerStillAnswersReady`, `ADatabaseThatDoesNotAnswer_IsUnhealthy_WhateverServiceBusSays` and `ADegradedCheckThatHangs_TimesOutDegraded`. The end-to-end fixture waited on a 200 from each readiness address to know Service Bus was up; it now also reads the body.
