# The template has no version tags and no changelog; a derived project names its baseline by commit

- **Date:** 2026-12-11
- **Decided by:** the owner, on 11 December 2026
- **Status:** Accepted

The template publishes no version tags and keeps no changelog. A derived project names the template commit it was derived from and the last one it took in `docs/template-commit.txt` (`derived-from:` and `last-taken:`), and takes later commits by the procedure in `.claude/skills/derivation/SKILL.md` ("Taking later template commits").

Chosen against tagging releases and keeping a `CHANGELOG.md`. Agents derive projects from the template and sync them, and an agent reads the commits since `last-taken` and the decision and runbook files they add directly: each commit message says what changed and why, a decision file says what was chosen and its re-add trigger, and a runbook says what a derived project must do to take a change. A tag would be a second name for a commit nobody asks for by version, and a changelog would restate those files and drift from them.

**Re-add trigger:** someone outside the owner's own projects takes the template, and needs a release to ask for and a summary of what changed between two.
