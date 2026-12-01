# On an ARM machine the worker's image could not be built, because Dependabot pinned the base image's index instead of its amd64 build

- **Found:** 2026-12-02
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-02

Seen running `OutboxToServiceBusIntegrationTests.CreateOrder_ShouldWriteAndProcessOutboxEvent` alone on an Apple silicon Mac with `STARTERAPP_ASPIRE_TESTS=true`. Every other resource came up healthy and `functions` was `FailedToStart`: the image build stopped with "no image found in image index for architecture arm64" on the runtime `FROM` in `src/StarterApp.Functions/Dockerfile`, and the test timed out after ten minutes waiting for `/api/health`.

The comment above that `FROM` says the digest is the linux/amd64 build itself, not the index over it, so that an ARM host needs no `--platform`. Dependabot's bump of 1 December 2026 (`141092b`, #96) replaced it with the digest of the index. Asked for both, the registry answers that the old digest (`5ce28171...`) is a single image manifest and the new one (`b3594abc...`) is an image index whose only platform entry is linux/amd64. CI runs on amd64 and so passed.

## What was wrong

The `FROM` now pins the amd64 image inside that index, `sha256:9a863713...`, read from the registry. With it the same test passed on the same Mac in 1 minute 13 seconds, the build warning that the image is linux/amd64 on an arm64 host and carrying on. Also learned from these runs: the Aspire stack starts on a Podman machine with no Docker socket linked, with `ASPIRE_CONTAINER_RUNTIME=podman` and the two variables `.githooks/podman-socket-env` prints set; which of the three it needs was not isolated. Only this one Aspire test was run.
