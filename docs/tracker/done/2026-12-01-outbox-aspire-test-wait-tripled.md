# The outbox Aspire test's wait went from 60 to 180 seconds with no quiet rerun cited

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

Seen in `tests/StarterApp.AppHost.Tests/OutboxToServiceBusIntegrationTests.cs`, changed by commit `7771794`: the poll for the published message went from 30 attempts to 90, two seconds apart. The commit and the comment beside the line give a loaded machine as the cause: the first send can take the SDK's whole 60 second try and then the 60 second claim lock.

The test still asserts that the message was published, so the behaviour is still checked. What changed is that a regression which makes the first publish take two minutes now passes. `AGENTS.md` accepts load as the cause of a failure only when a rerun on a quiet machine passes, and the commit cites no such rerun.

Confirmed by reading the commit. The test was not run for this entry.

To close it: run the test alone on a quiet machine with the old limit. If it passes, the wait is justified and this entry records the evidence. If it fails, the slow first send is a defect of its own.

## What was wrong

Nothing in the test; the evidence was missing. On 2 December 2026 the test was run alone on a quiet Mac (nothing else building or testing, the stack on Podman) with the limit put back to 30 attempts in a throwaway tree. The order was created at 06:17:59.9, the outbox processor took the message at 06:18:03.5 and published it at 06:18:04.0: about four seconds, and the outbox assertions passed inside the old 60 seconds. A second run on `main`'s 90 attempts published in the same four seconds and the whole test passed in 1 minute 13 seconds. So a quiet machine does not need the longer wait, which is the rerun `AGENTS.md` asks for before load is named as the cause. The slow first send on a loaded shared machine was not reproduced here. The limit stays at 90 attempts: it only matters where the machine is loaded.

The first of those runs failed after its outbox assertions, on the worker's image, for a reason of its own: `2026-12-02-functions-base-digest-became-an-index.md`.
