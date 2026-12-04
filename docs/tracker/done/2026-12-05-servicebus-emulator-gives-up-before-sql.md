# The local Service Bus emulator gives up before its SQL container is listening, and the stack waits on it forever

- **Found:** 2026-12-05
- **Who can move it:** an agent working on the AppHost
- **Waits on:** nothing
- **Done:** 2026-12-05

Seen in a derived project on Windows with Podman: `servicebus-emulator:2.0.0` exited twice with `Unrecoverable action : SQL Health Check failed with error SQL DB Unhealthly. ; halting execution.`, and the API, migrator and worker waited on it without end. Reproduced here on 5 December 2026 with Podman on macOS: the emulator alone, with its SQL host not yet running, retries five times 15 seconds apart and then halts, about two minutes in.

## What was wrong

The emulator's own wait for SQL ends after five retries, and Aspire (13.6) starts it beside its SQL container with no wait and no restart, so a SQL container slower than two minutes (a cold image pull, an emulated amd64 image on Apple silicon, a loaded machine) left it stopped for good. The emulator now runs with `--restart on-failure` (`WithContainerRuntimeArgs` in `dev/StarterApp.AppHost/Program.cs`). In the reproduction it was restarted once after halting, and came up ("Emulator Service is Successfully Up!") within 40 seconds of SQL starting. No automated test covers it: it needs SQL to be slow on purpose. `SQL_WAIT_INTERVAL`, which some guides name, appears nowhere in the 2.0.0 image and was not used. A plain TCP check on SQL would not work either, since Podman's port forwarder accepts the connection before SQL listens.
