# One health address per job: /alive, /health/ready and /healthiness

- **Date:** 2026-12-04
- **Decided by:** the owner
- **Status:** Superseded by 2026-12-04-health-liveness-and-readiness.md

The API answers three health addresses, one for each thing a caller does with the answer:

- `/alive`: the process answers, nothing else is checked. For a probe that restarts or replaces an instance.
- `/health/ready`: the database answers and holds this build's schema. For the probe before traffic and a slot swap's warm-up.
- `/healthiness`: every dependency (database, Service Bus, payload archive), each with its time. For alerts.

The worker has the same split: `/api/alive` and `/api/health` (`2026-12-04-a-restarting-probe-checks-liveness-only.md`).

`/health` (every check at once), `/health/live` (the same as `/alive`) and `/liveness` (a third process-only check) are gone. They came in one at a time, each in the name a tool expected (the first version, Kubernetes-style probes, an outside monitor), and none was taken away when the next came. A person setting up a probe could not tell which to use: a team pointed a platform's restarting health check at readiness. The alternative was to keep them all as aliases, which costs nothing to run but leaves that question for every new deployment.

A deployment whose probe or monitor still calls a removed address gets a 404. `/health` and `/liveness` stay in `WebAppHosting.ServerPathPrefixes` for that reason: without them the web app's fallback would answer `/liveness` with its page and a 200, and an old monitor would report a healthy service it never checked. Move each probe to the address for its job before taking this change.

**Re-add trigger:** a platform that can probe only a fixed path the API does not answer. Then that one path is mapped to the check for its job, with the platform named beside it.
