# Dependabot's next bump of the Functions base image will pin its index again, and an ARM machine will again fail to build the worker

- **Found:** 2026-12-02
- **Who can move it:** the owner
- **Waits on:** the owner's choice between the options below

`src/StarterApp.Functions/Dockerfile` pins the runtime image by the digest of its linux/amd64 build, so an ARM host builds it with no `--platform`. Dependabot writes the digest of the image index, which has no arm64 entry, so its bump of 1 December 2026 broke the build on ARM until the digest was put back by hand (`docs/tracker/done/2026-12-02-functions-base-digest-became-an-index.md`). Nothing stops the next bump doing the same, and CI will not see it, because CI runs on amd64 and the Aspire tests are not part of the local gate.

Confirmed for the one bump that happened. That the next one behaves the same is expected from how Dependabot resolves a tag, not observed.

Options: leave this image out of Dependabot and move its digest by hand when the base is patched; keep Dependabot and correct the digest after each bump, with a note in the Dockerfile's comment to say so; or pin the index and give the build its platform another way, which the comment says a registry build that scans the file cannot read.
