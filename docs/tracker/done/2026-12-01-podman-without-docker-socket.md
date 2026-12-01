# On a Mac where Podman has no /var/run/docker.sock, the integration tests cannot start containers

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

`README.md` says that with Podman, `podman machine start` is the whole fix for a `DockerUnavailable` test failure. On a Mac whose Podman was installed without administrator rights, the machine was running and every Testcontainers test still failed with `DockerUnavailableException` on `unix:///var/run/docker.sock`, because the helper that links that path needs an administrator.

Setting `DOCKER_HOST` to the machine's API socket (`podman machine inspect --format '{{.ConnectionInfo.PodmanSocket.Path}}'`) got past that, and then every test failed creating the Ryuk container: Podman could not mount the host-side socket path inside the VM. Also setting `TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE` to the socket's path inside the VM (`podman info --format '{{.Host.RemoteSocket.Path}}'`, `/run/user/502/podman/podman.sock` on a rootless machine) made the integration tests pass. The run that failed at Ryuk left its database and storage containers behind, with nothing to reap them.

Confirmed at the time for `tests/StarterApp.Tests` integration tests only. Since then (corrected 2 December 2026): the pre-push gate runs in this setup, and the hooks set both variables themselves through `.githooks/podman-socket-env` (`42b3427`). The Aspire stack starts in it too: with `ASPIRE_CONTAINER_RUNTIME=podman` and those two variables set, `OutboxToServiceBusIntegrationTests.CreateOrder_ShouldWriteAndProcessOutboxEvent` passed on 2 December 2026 (`2026-12-02-functions-base-digest-became-an-index.md`); the other Aspire tests were not run, and which of the three variables Aspire needs was not isolated. `web/e2e/run-e2e.sh` runs in it as it is, since it calls `podman` itself: a derived project's whole browser suite passed that way on 2 December 2026. The owner's word on the same day is that Podman has always run every kind of test here, the DAST and performance scripts included; those two were not run for this entry.

## What was wrong

The README told a Podman user that starting the machine was enough, which holds only where `/var/run/docker.sock` exists. It now gives the two exports, each derived from Podman itself rather than a fixed path, and says what goes wrong with only the first. Checked by running the integration tests with exactly those two values, and the full pre-push gate with them set.
