---
paths:
  - "src/StarterApp.DbMigrator/**"
  - "src/StarterApp.Application/Infrastructure/Identity/**"
  - "src/StarterApp.Application/Infrastructure/Tenancy/**"
  - "src/StarterApp.ServiceDefaults/DatabaseLoginGuard*.cs"
  - "dev/StarterApp.AppHost/**"
  - ".github/workflows/**"
  - ".github/actions/**"
  - "**/Dockerfile"
---
# High-risk changes

Review depth follows risk, and there are two tiers. A change is **high risk** when it adds, edits or deletes a file under a path above (migrations and database roles, identity and sessions, owner and tenant access control, the AppHost that describes what is deployed, the CI and deploy workflows, the images), or does something a rollback of the code cannot undo, wherever it lives: a Contract migration, a delete of rows or blobs, a message already sent. Every other change is **ordinary**. Nothing computes the tier: the author reads this list and the diff, and the hand-over's "Riskiest parts" starts with the tier and the paths that set it (`AGENTS.md`, "Running a task").

The template moves and records no money. A derived project adds the paths that do, and its own infrastructure code, to `paths:` above, and "a money rule: a worked example in figures" to the evidence below.

**Every change** gets its author's own read of the whole diff, the removal questions over the files it touched (`.claude/skills/removal-on-merit/SKILL.md`) and the gate.

**A high-risk change also gets**, each done by an agent:

- **Its test from a second agent,** always (`.claude/skills/testing-strategy/reference/test-worth.md`, "The test for a fix has a second author"). The author-writes-it-first route there is for an ordinary change only.
- **A review by an agent that has not seen the author's reasoning.** Run the branch review (`.claude/workflows/architect-review.js`), or brief a fresh agent with the diff and the rule the change implements, never with the author's account of why it is right. Having reviewed it, the same agent tries to break it: two callers at once, the values on each side of every boundary, and a failure half-way through (after the first write, between the provider's answer and the save, in the middle of a script).
- **The suites the push gate leaves out,** run and counted: the Aspire end-to-end tests and the browser tests (the commands are in `AGENTS.md`).
- **Evidence for its kind.** A migration: run against a database that holds rows in the tables it touches, with what those rows were before and after, because the tests run every script on empty tables. An AppHost change: the publish output (the `aspire publish` command in `AGENTS.md`) read, and what changed in it said in a sentence or two. A workflow change: its run on the pushed commit read to the end, or the hand-over says it has not run. Something that cannot be undone: what was kept that could restore it, or that nothing can.

What could not be done (no second agent in this harness, a workflow only GitHub can run) goes first in the hand-over, under what is waiting on the person.
