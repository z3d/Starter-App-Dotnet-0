# No third-party plugin is enabled for every session

- **Date:** 2026-12-11
- **Decided by:** the owner, on 11 December 2026
- **Status:** Accepted

`.claude/settings.json` enables no plugin and names no plugin marketplace. The `ponytail` plugin, enabled there since the simplification review of September 2026, is removed.

Chosen against pinning it to a reviewed commit, and against leaving it enabled.

Why. It was enabled unpinned from one author's repository and runs lifecycle hooks of its own, so every session in this repository, and in every project derived from it, ran whatever that repository held that day. A session that wants it enables it in its own user settings.

**Re-add trigger:** None for an unpinned plugin. A plugin the repository's own rules depend on would be pinned to a commit and recorded here.
