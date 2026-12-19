# A job's reports stay on the machine when a self-hosted runner ran it

- **Date:** 2026-12-19
- **Decided by:** the owner, 19 December 2026 ("yes, make the change")
- **Status:** Accepted

Every report a workflow keeps (the browser report and the containers' logs on a failed CI job, the CodeQL SARIF of a private repository, the DAST, k6 and mutation reports) goes through `.github/actions/keep-report`. On a GitHub-hosted runner it uploads an artifact as before. On a self-hosted runner it copies the files to `~/ci-reports/<owner>/<repo>/<name>/<run>-<attempt>/` on that machine, says where in the log and the job summary, and removes that report's folders older than its retention days. The alternative was to keep uploading and pay for artifact storage, or wait for the monthly allowance to come back.

A private repository on GitHub Free has 500 MB of artifact storage, counted as GB-hours over the month, and shared by every repository of the organisation. Derived products run nightly DAST and k6 on their own runners and upload a report each time; in December 2026 that used the month's allowance by the 17th, and every job with an upload step then failed at that step, scans that had passed included. A self-hosted machine has the disk, and the person who reads a report is on that machine. What is lost: a report kept there cannot be downloaded from the run's page on GitHub.

**Re-add trigger:** the organisation pays for artifact storage, or reports must be read by someone who cannot reach the runner's machine; then the self-hosted step uploads too.
