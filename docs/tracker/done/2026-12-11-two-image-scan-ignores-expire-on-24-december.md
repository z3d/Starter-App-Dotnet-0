# Two image-scan findings are ignored until 24 December 2026, and the scan fails after that unless the base images move

- **Found:** 2026-12-11
- **Who can move it:** an agent, once Microsoft publishes base images that carry the fixes
- **Waits on:** nothing
- **Done:** 2026-12-23

`.trivyignore` skips two HIGH findings in the image scan of `ci.yml` (`docker-build`), each with `exp:2026-12-24`. On that date Trivy stops ignoring them, and the scan fails in the template and in every project derived from it before the base images move, whatever else changed. An outside review of `c875542` noted that no open tracker entry covered this.

- **CVE-2026-136270**, glibc "OUTPUT_CHARSET is not sanitized", fixed in Ubuntu's 2.39-0ubuntu8.13. It is in the chiseled `aspnet` and `runtime` bases of `src/StarterApp.Api/Dockerfile` and `src/StarterApp.DbMigrator/Dockerfile`, which have no package manager to upgrade it with; Microsoft's builds of 8 December 2026, the newest on 10 December, still ship 8.12. Nothing in the repository sets `OUTPUT_CHARSET` from input. The Functions base carries 8.13 already.
- **CVE-2026-133292**, `Microsoft.AspNetCore.Mvc.NewtonsoftJson` 10.0.0, fixed in 10.0.16, inside the Azure Functions host that the base of `src/StarterApp.Functions/Dockerfile` ships (`azure-functions-host/`), newest host build 4.1056.250-2 included. No project here references the package.

What to do, for each, before 24 December 2026:

1. Look for a newer base build: the tag's index in the registry, and for the Functions image its versioned tags too (`/v2/azure-functions/dotnet-isolated/tags/list`, as `docs/tracker/done/2026-12-10-functions-base-image-carries-the-old-runtime.md` found).
2. Pin the fixed build by digest in the `FROM` of each Dockerfile it affects; the Functions base is pinned by the digest of its linux/amd64 build and moved by hand (`docs/decisions/2026-12-02-functions-base-image-moves-by-hand.md`).
3. Build the images and run the scan without the entry; when it passes, remove the entry from `.trivyignore`.
4. If no fixed build exists by then, extending an expiry is a new reason and a new date in `.trivyignore`, agreed with the owner, never a silent bump.

A derived project carries the same two entries and the same date, and does the same in its own Dockerfiles.

## What was wrong

Two HIGH findings sat in Microsoft's base images, which then had no fixed build. Fixed builds exist now, and all three Dockerfiles pin them: `aspnet` and `runtime` `10.0-noble-chiseled` as built on 15 December 2026, and the Functions base 4.1056.260-0 of 22 December, whose host carries `Microsoft.AspNetCore.Mvc.NewtonsoftJson` 10.0.16 and which has glibc 2.39-0ubuntu8.13. Both entries are gone from `.trivyignore`.

That Functions base also carries `login` and `passwd` 4ubuntu3.4, so the upgrade step added for CVE-2026-150246 (`2026-12-18-the-functions-image-ships-a-login-with-a-high-cve.md`) is gone, and the image build no longer reaches Ubuntu's archive.

Checked on 23 December 2026 by scanning each base from the registry with no ignore file (Trivy 0.76.2, CRITICAL and HIGH, unfixed ignored): 0 findings in each of the three. The `aspnet` build pinned before, scanned the same way, still reports CVE-2026-136270.
