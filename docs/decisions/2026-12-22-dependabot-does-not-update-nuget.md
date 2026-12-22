# Dependabot does not update NuGet packages

- **Date:** 2026-12-22
- **Decided by:** the owner
- **Status:** Accepted

NuGet versions move by hand: change the version in `Directory.Packages.props`, run `dotnet restore --force-evaluate`, and commit the regenerated `packages.lock.json` files with it. The weekly Packages check says what has fallen behind, and the build fails on a known advisory (`NU1901` to `NU1904`). That check restores too, so an advisory shows within a week even when nobody builds.

The repository's vulnerability alerts are on, for npm and GitHub Actions. They do not cover NuGet: GitHub reads the project files and neither `Directory.Packages.props` nor the lock files, so on 22 December 2026 it listed 70 of the 274 packages, every one as version `>= 0`. Dependabot's security updates stay off: a NuGet one would carry the same stale lock files.

The alternative was built on a branch the same day and dropped before it was merged. Dependabot opened the pull requests, and a workflow regenerated the lock files and pushed them to the pull request. Three things decided against it:

- **It needs a standing key.** GitHub starts no unattended CI for a commit pushed with `GITHUB_TOKEN`, so the workflow needed a deploy key that can write to this public repository and does not expire.
- **Dependabot's own lock file support is not reliable here.** With central versions, a locked restore and projects that reference each other, it can leave lock files stale or open no pull request at all (dependabot/dependabot-core issue 13950 and pull request 16636, both open on 22 December 2026). The workflow was a workaround, and it had not been proven on a real Dependabot pull request.
- **It saves little.** The weekly check and the advisory errors already say when to act, and the change by hand is one edit and one command.

What is given up: a ready-made pull request each week, and Dependabot's wait of seven days before it offers a new release. A routine bump by hand should leave a release that week too, by when a hijacked one has usually been pulled; a security fix does not wait.

The lock files and the holds in `.package-drift-ignore` were not in question. Either way every build restores exactly the committed versions, and a held package stays held until its date.

**Re-add trigger:** Dependabot's own NuGet pull requests carry every lock file and pass a locked restore in a repository with central versions and locked mode, with no workflow or key of ours.
