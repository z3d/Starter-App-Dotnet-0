# A probe that restarts an instance checks liveness only, and the worker has a liveness address of its own

- **Date:** 2026-12-04
- **Decided by:** the owner
- **Status:** Superseded by 2026-12-04-health-liveness-and-readiness.md

The worker now answers `GET /api/alive` (`AliveFunction`, no sign-in) with 200 and checks nothing. A probe that restarts or replaces an instance when it fails, such as an Azure App Service health check, is pointed at the liveness addresses: the API's `/alive` and the worker's `/api/alive`. The readiness addresses (the API's `/health/ready` and the worker's `/api/health`) are for the probe before traffic (a slot swap's warm-up path, the deployment runbook's step 4) and for alerts.

The alternative was to give the restarting probe the readiness address, which a deployed product did. App Service then ran the full check every minute on every instance: the worker peeked every queue and opened a session on each session subscription, and the API checked the database. A fault in Service Bus or the database, which a restart cannot fix, marked every instance unhealthy, and App Service replaced them after the eviction window, taking the whole service down for a fault elsewhere. The worker's health check was always meant for readiness and never liveness (`docs/DECISIONS.md`, 2026-11-23), but the worker had no liveness address to give the probe instead.

**Re-add trigger:** a fault that leaves the process answering HTTP but unable to do its work, and that a restart does cure (a wedged trigger listener, an exhausted pool that never recovers). Then that one fault gets a narrow check on the liveness address, never the whole readiness check.
