# The API's readiness answers 503 only when the database or its schema fails and every other dependency degrades; the worker's does not degrade; a stand-in is healthy

- **Date:** 2026-12-06
- **Decided by:** the owner, after a review on 6 December 2026
- **Status:** Accepted

`/health/readiness` on the API answers 503 only when the `database` or `database-schema` check fails. Service Bus, the payload archive, Redis and browser session cleanup report `Degraded` when they fail: the answer is still 200, the body's `status` is `Degraded` and names the check, and the health check service logs a Warning with the check's name.

The alternative, in place until now, answered 503 when Service Bus or the archive was down. A load balancer or a container platform that reads readiness then took every API replica out of rotation at once, for an outage the API serves through: a change is written with its event in the outbox, and the outbox publishes when Service Bus returns; payload capture drops what it cannot write and the request is still served; the by-id query cache falls back to the database. The whole API was down for a fault that would have cost only late events.

**The API degrades and the worker does not.** The worker's `/api/health/readiness` stays as it was: 503 when it cannot read one of its subscriptions or reach the database. The reason the API degrades is rotation: a 503 takes a replica out of the traffic it could still serve. The worker takes no traffic, so a 503 costs it nothing while it runs, and a worker that cannot read a subscription cannot do its job; a deployment that gates on the status code must still stop one whose identity was never given the right to listen. The worker's checks were made to degrade for a few hours on 6 December 2026 and put back the same day for this reason.

**Redis was meant to degrade already and did not.** Its registration already said `Degraded`, but `DistributedCacheHealthCheck` returned `Unhealthy` itself, and a registration's failure status applies only to a check that throws. The three checks (`ServiceBusHealthCheck`, `PayloadArchiveHealthCheck`, `DistributedCacheHealthCheck`) now return their registration's failure status, so the registration is the one place that says what a failure means. A check written from now on does the same: `new HealthCheckResult(context.Registration.FailureStatus, ...)`, never `HealthCheckResult.Unhealthy(...)`.

**What a 200 from the API no longer says.** A probe or an alert that read the API's "200" as "everything answers" must now read the body, whose `status` is `Healthy` only when every check passes. The end-to-end fixture does (`AspireE2EFixture`). An alert on 503 still means the service cannot work, and a 200 from the worker still means every one of its checks passed.

**A stand-in is healthy.** A provider that stands in for a real one until the real one is configured (a fake payment or exchange-rate provider) reports `Healthy`, with a description that says it is a stand-in. `Degraded` means something is wrong now; a stand-in working as built is not wrong, and a check that is always `Degraded` hides the day another one degrades. This template has no such check; the rule is here, and in `.claude/rules/backend.md`, for a product that has one.

**Re-add trigger:** a dependency without which the API cannot serve most requests (then that one check's registration fails readiness, with the reason beside it), or a platform that restarts or removes a running worker on its readiness answer during a Service Bus outage (then that platform's probe moves to liveness, as `2026-12-04-health-liveness-and-readiness.md` says; the worker's readiness does not start to degrade).
