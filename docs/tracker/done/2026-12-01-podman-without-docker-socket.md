# On a Mac where Podman has no /var/run/docker.sock, the integration tests cannot start containers

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

`README.md` says that with Podman, `podman machine start` is the whole fix for a `DockerUnavailable` test failure. On a Mac whose Podman was installed without administrator rights, the machine was running and every Testcontainers test still failed with `DockerUnavailableException` on `unix:///var/run/docker.sock`, because the helper that links that path needs an administrator.

Setting `DOCKER_HOST` to the machine's API socket (`podman machine inspect --format '{{.ConnectionInfo.PodmanSocket.Path}}'`) got past that, and then every test failed creating the Ryuk container: Podman could not mount the host-side socket path inside the VM. Also setting `TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE` to the socket's path inside the VM (`podman info --format '{{.Host.RemoteSocket.Path}}'`, `/run/user/502/podman/podman.sock` on a rootless machine) made the integration tests pass. The run that failed at Ryuk left its database and storage containers behind, with nothing to reap them.

Confirmed for `tests/StarterApp.Tests` integration tests only. Not tried: the Aspire tests, `dast/run-dast.sh`, `web/e2e/run-e2e.sh` and the pre-push gate, any of which may need the same two variables.

## What was wrong

The README told a Podman user that starting the machine was enough, which holds only where `/var/run/docker.sock` exists. It now gives the two exports, each derived from Podman itself rather than a fixed path, and says what goes wrong with only the first. Checked by running the integration tests with exactly those two values, and the full pre-push gate with them set.
