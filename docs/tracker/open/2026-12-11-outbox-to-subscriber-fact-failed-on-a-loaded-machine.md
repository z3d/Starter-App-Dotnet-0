# The outbox-to-subscriber end-to-end fact failed twice on a loaded machine and passed on a fresh stack

- **Found:** 2026-12-11
- **Who can move it:** an agent
- **Waits on:** nothing

`OutboxToServiceBusIntegrationTests.CreateOrder_ShouldWriteAndProcessOutboxEvent`, run with `STARTERAPP_ASPIRE_TESTS=true` and `ASPIRE_CONTAINER_RUNTIME=podman` on the work Mac (branch `relook-publish`, after the publish, lock-file and package-drift commits), failed in the full AppHost run (31 of 32 passed): the outbox row was processed and the outbound `order.created.v1` capture was archived, but no `OrderConfirmationEmailFunction` capture arrived within 60 seconds (`System.TimeoutException` from `PollForBlobContentsAsync`). Run alone on the same persistent stack it failed earlier, at `Assert.NotNull(processedOnUtc)` (the outbox processor had not sent within 180 seconds), and the test host then took 38 minutes to end. That stack's `servicebus-mssql` container logged `Login failed for user 'sa'. Reason: Failed to open the explicitly specified database 'SbMessageContainerDatabase00001'` repeatedly and later exited 137, not OOM-killed.

Four other worktrees' Aspire stacks were running at the time, and two of their `servicebus-mssql` containers had also exited 137. After the stack was removed by name, the fact passed alone in 50 seconds, and the whole AppHost suite then passed 32 of 32.

The cause is unconfirmed. The Service Bus emulator's SQL container losing its databases under load fits what was seen, but it was not reproduced on a quiet machine, and nothing here shows whether the commits under test played a part (none of them touches the outbox, the Functions host or Service Bus).

Seen again on 2026-12-12 on branch `two-issuers` (the two-issuer identity change, which touches neither the outbox, the Functions host nor Service Bus), with six other worktrees' stacks in the 8 GB Podman VM: in the full opt-in run it timed out waiting for the subscriber's capture; run alone on the same persistent stack it failed at `Assert.NotNull(processedOnUtc)`, and that stack's `servicebus-mssql` logged the same `Failed to open the explicitly specified database 'SbMessageContainerDatabase00001'`. After the stack was removed by name it passed alone in 7 seconds. The cause is still unconfirmed.
