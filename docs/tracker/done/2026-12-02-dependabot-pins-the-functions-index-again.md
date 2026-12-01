# Dependabot's next bump of the Functions base image will pin its index again, and an ARM machine will again fail to build the worker

- **Found:** 2026-12-02
- **Who can move it:** the owner
- **Waits on:** the owner's choice between the options below
- **Done:** 2026-12-02

`src/StarterApp.Functions/Dockerfile` pins the runtime image by the digest of its linux/amd64 build, so an ARM host builds it with no `--platform`. Dependabot writes the digest of the image index, which has no arm64 entry, so its bump of 1 December 2026 broke the build on ARM until the digest was put back by hand (`docs/tracker/done/2026-12-02-functions-base-digest-became-an-index.md`). Nothing stops the next bump doing the same, and CI will not see it, because CI runs on amd64 and the Aspire tests are not part of the local gate.

Confirmed for the one bump that happened. That the next one behaves the same is expected from how Dependabot resolves a tag, not observed.

Options: leave this image out of Dependabot and move its digest by hand when the base is patched; keep Dependabot and correct the digest after each bump, with a note in the Dockerfile's comment to say so; or pin the index and give the build its platform another way, which the comment says a registry build that scans the file cannot read.

## What was wrong

The owner chose the first option on 2 December 2026 (`docs/decisions/2026-12-02-functions-base-image-moves-by-hand.md`). `.github/dependabot.yml` now ignores the Functions base image altogether, where it used to ignore only a new major, so Dependabot opens no pull request that moves its digest. Checked by reading the configuration and running the convention tests. Not observed: a Dependabot run that skips the image, which only the next weekly run can show.
