# The image that builds the web app holds Node 26.14.0, which CVE-2026-143945 affects

- **Found:** 2026-12-24
- **Who can move it:** nobody; fixed
- **Waits on:** nothing
- **Done:** 2026-12-24

The API's Dockerfile pinned `node:26-alpine` at a digest that holds Node 26.14.0. Red Hat's page for CVE-2026-143945 (https://access.redhat.com/security/cve/cve-2026-143945, read 24 December 2026) describes a use-after-free in the JSON parser of Node 26 before 26.15.1, reached by sending malformed, deeply nested JSON to a Node service. The page was the only source read; cve.org and NVD returned no record.

## What was wrong

Nothing that ships: Node is the `web` build stage only, the final image is the .NET runtime with the built files copied in, and no deployed process runs Node. The pin is moved so an image scan does not name it and the build does not run an affected Node. The new digest is the registry's `26.15.1-alpine` (the same as `26-alpine` on the day), and `node --version` in it prints v26.15.1. CI's `setup-node` asks for `26` and takes the latest by itself.

Run: the `web` stage builds on the new pin (`podman build --target web`). The whole image was not built.
