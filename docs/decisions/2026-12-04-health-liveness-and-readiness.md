# Two health addresses on each host: /health/liveness and /health/readiness

- **Date:** 2026-12-04
- **Decided by:** the owner, taking the names a derived project's tech lead chose
- **Status:** Accepted
- **Replaces:** 2026-12-04-one-health-address-per-job.md

The API and the worker each answer two health addresses, with the same names:

- `/health/liveness` (the worker: `/api/health/liveness`): the process answers with the time and nothing else is checked. For a probe that restarts or replaces an instance, such as an App Service health check.
- `/health/readiness` (the worker: `/api/health/readiness`): on the API, every check, all tagged `ready` (the database and its schema, browser session cleanup, and Redis, Service Bus and the payload archive when configured), each listed with its time; on the worker, every subscription it reads and the database. For the probe before traffic (a slot swap's warm-up, the deployment runbook's step 4), the local stack's wait, and alerts.

`/health`, `/health/ready`, `/health/live`, `/alive`, `/liveness` and `/healthiness` are gone, and so are the worker's `/api/health` and `/api/alive`. Earlier the same day the template kept `/alive`, `/health/ready` and `/healthiness`; a derived project had meanwhile named its probes `liveness` and `readiness`, which say what each is for, and the template takes those names so the two do not differ.

It also replaces `2026-12-04-a-restarting-probe-checks-liveness-only.md`, whose rule it keeps: a restarting probe on readiness replaces every instance when a shared dependency fails, a fault a restart cannot fix, so liveness checks nothing. The `durable` and `live` tags fed only the removed addresses, so every API check is tagged `ready` and ServiceDefaults' `self` check, the only `live` one, is gone. Readiness and the old deep check are merged because both were read before traffic or by an alert, never by a restarting probe, and a second address left the choice to every new deployment.

A probe or monitor that still calls a removed address gets a 404. `/alive`, `/liveness` and `/healthiness` stay in `WebAppHosting.ServerPathPrefixes` for that reason: without them the web app's fallback would answer them with its page and a 200, and an old monitor would report a healthy service it never checked. Move each probe to the address for its job before taking this change.

**Re-add trigger:** a fault that leaves the process answering HTTP but unable to work, which a restart does cure (a wedged trigger listener, a pool that never recovers): that one fault gets a narrow check on liveness, never the readiness checks. Or a platform that can probe only a fixed path: that one path is mapped to the check for its job, with the platform named beside it.
