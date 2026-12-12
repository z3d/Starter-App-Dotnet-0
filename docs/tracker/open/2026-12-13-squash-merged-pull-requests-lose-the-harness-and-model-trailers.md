# Squash-merged pull requests land on main without the Harness and Model trailers

- **Found:** 2026-12-13
- **Who can move it:** the owner
- **Waits on:** the owner's choice between merging pull requests another way and a check in CI

Of the last 286 commits on `main` not made by a bot, three answer nothing to `git log --format='%(trailers:key=Model)'`: f84634f (#113), f4615f6 (#101) and b1a85a5 (#100). All three are pull requests squash-merged on GitHub.

Confirmed for f84634f: its message holds `Harness:` and `Model:` lines, but GitHub added the `Co-authored-by` lines after a blank line, so the two are no longer in the last paragraph and git does not read them as trailers. The messages of the other two were not read. `.githooks/commit-msg` runs only on a local commit, so nothing checks the message GitHub writes for a squash merge, and no workflow checks trailers on `main`. The README and `AGENTS.md` say every agent commit carries them.
