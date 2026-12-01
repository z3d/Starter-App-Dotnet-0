# The outbox Aspire test's wait went from 60 to 180 seconds with no quiet rerun cited

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in `tests/StarterApp.AppHost.Tests/OutboxToServiceBusIntegrationTests.cs`, changed by commit `7771794`: the poll for the published message went from 30 attempts to 90, two seconds apart. The commit and the comment beside the line give a loaded machine as the cause: the first send can take the SDK's whole 60 second try and then the 60 second claim lock.

The test still asserts that the message was published, so the behaviour is still checked. What changed is that a regression which makes the first publish take two minutes now passes. `AGENTS.md` accepts load as the cause of a failure only when a rerun on a quiet machine passes, and the commit cites no such rerun.

Confirmed by reading the commit. The test was not run for this entry.

To close it: run the test alone on a quiet machine with the old limit. If it passes, the wait is justified and this entry records the evidence. If it fails, the slow first send is a defect of its own.
