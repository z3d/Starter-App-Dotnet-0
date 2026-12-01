# Each decision and each tracker entry is its own file, named by date and topic

- **Date:** 2026-12-01
- **Decided by:** the owner
- **Status:** Accepted

A decision is a file in `docs/decisions/` and a piece of open work or a defect is a file in `docs/tracker/open/`, moved to `docs/tracker/done/` with `git mv` by the change that closes it. Each is named `YYYY-MM-DD-short-topic.md`, with header lines the folder's README gives. There is no index file; the folder listing is the index. `docs/DECISIONS.md` and `docs/ARCHITECTURE_REVIEW.md` are frozen as history: their text stays where it is and is searched there, and `RecordFolderConventionTests` fails if either gains a `## ` section.

The alternative was to keep appending to the two shared files. Every pull request that recorded something added it at the same spot in one of them, so of two open pull requests the second to merge conflicted, and resolving it meant a push that dismissed the reviewer's approval. The files had also grown too big to read whole (`docs/DECISIONS.md` was 123 KB in 48 sections). Numbering the files was rejected for the same reason as numbering migrations by hand: two branches take the same number. An index or list file was rejected because it would be the shared edit point again.

**Re-add trigger:** none for the shared files. If the folders grow too large to list usefully, split them by year, never into one file.
