# The Functions base image is left out of Dependabot and its digest is moved by hand

- **Date:** 2026-12-02
- **Decided by:** the owner
- **Status:** Accepted

`src/StarterApp.Functions/Dockerfile` pins the Azure Functions runtime image by the digest of its linux/amd64 build, so that an ARM machine builds the worker with no `--platform`. Dependabot pins the digest of the image index instead, which has no arm64 entry: its bump of 1 December 2026 stopped the worker's image building on an ARM Mac, and CI, which runs on amd64, did not see it. Dependabot now ignores this image altogether.

The alternatives were to keep Dependabot and correct the digest after each bump, which leaves the build broken on ARM from the bump until someone notices, or to pin the index and give the build its platform another way, which a registry build that scans the Dockerfile for base images cannot read.

The cost is that nothing proposes a patched base any more. To move it: read the tag's index from the registry, take the digest of its linux/amd64 entry, and put that in the `FROM`. The image scan in CI still fails on a HIGH or CRITICAL finding in the built image, so a base that needs patching still shows up there.

**Re-add trigger:** the runtime image publishes an arm64 build, so the index can be pinned and Dependabot can move it; or a base patch is missed for long enough to matter.
