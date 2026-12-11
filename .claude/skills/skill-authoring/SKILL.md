---
name: skill-authoring
description: Adding or changing agent skills in this repo, and turning something learned in a session (a review or audit finding, a correction from the owner, a trap that cost time) into the durable thing that stops it recurring - a test, a hook, a rule, a line in AGENTS.md or a skill. Covers the four-tier structure, what earns tokens at each tier, safety gates for operational skills and the authoring checklist. Use when creating or restructuring a skill, when the owner says "remember this", "make a skill for this" or "so it doesn't happen again", or at the end of a review, audit or incident.
user-invocable: true
---

# Skill Authoring Conventions

## Starting from a lesson

A lesson kept only in a conversation is lost when the context is summarised. Say it in one sentence ("when X, do Y, because Z happened"); if you can't name what went wrong without it, or the code, the git history or a skill already says it, there is nothing to keep. Then put it in the strongest place that fits, taking the first row that does:

| The lesson is | It becomes |
|---|---|
| Something a machine can check | A convention test or a `PreToolUse` hook in `.claude/hooks/`. An instruction is a request; a test or hook is enforcement |
| True only inside one module or folder | A path-scoped file in `.claude/rules/` (YAML `paths:` frontmatter, loaded when a matching file is touched); a skill takes the same `paths:` when it is longer than a rule |
| Needed by every session, in one line | A line in `AGENTS.md`, in the section it belongs to; the file stays under 24 KB (`AgentInstructionConventionTests`; bytes, because one long line is still one line) and repeats nothing a rule or a skill says |
| A procedure, a checklist or reference material needed sometimes | A skill. Read every skill's `description` first and add to the one that covers the job; a new skill is for a new job |
| About the owner, or about the agent harness and not this repo | The harness's own memory (Claude Code keeps one per project outside the repo) |

Most lessons end as a test or one line. This is Anthropic's guidance (`code.claude.com/docs/en/memory`, `features-overview`).

## The four tiers

Skills here follow four tiers of progressive disclosure. Each tier has a budget, and content lives at the **deepest tier that still gets it read in time**:

1. **`AGENTS.md`** — always loaded, in every session and every subagent, and put back after a compaction (Claude Code reads it through the `@AGENTS.md` import in `CLAUDE.md`, or directly when no `CLAUDE.md` exists). A rule for one area is a path-scoped file in `.claude/rules/`, which costs nothing until a matching file is read. Commands, recorded decisions with re-add triggers, cross-cutting gotchas, non-inferable domain facts. Nothing that also lives in a skill.
2. **Frontmatter `description`** — always loaded; it is the trigger. State *when to use the skill*, not just what it covers. A vague description means the skill loads at the wrong time or never.
3. **`SKILL.md` body** — loaded when triggered. A **~40–60 line entry point that routes**: the rules an agent must not get wrong, each with its one-line why, plus a Depth table linking to references. Not the place for the depth itself. The rules come first in the body: after a context compaction only the start of an invoked skill may survive.
4. **`reference/*.md`** beside the skill — loaded only when followed. Full code shapes, failure-mode catalogues, subsystem narratives. Depth is *relocated* here, never deleted.

What is deleted rather than relocated: generic engineering behaviour (reproduce-then-fix, run the tests, don't guess) — the model does this natively — and synthetic examples that shadow real code. Point at the real handler or `docs/exemplars/` instead.

Shared context lives in `AGENTS.md`, referenced not restated — duplicated context drifts and then disagrees. End every skill with **Related skills**.

## Operational skills (anything that executes a workflow)

- **Phase structure with an explicit approval gate:** context-gathering → analysis → plan → STOP for approval → execute. Anything destructive, externally visible, or production-affecting sits behind the gate.
- **Environment-safety preamble:** pin the target environment/subscription first, re-pin on every switch of operation type. Never rely on ambient context.
- **Verification-link-first reporting:** every claim carries what's needed to confirm it independently — the exact query, blob name, git command.
- **Generate, don't execute** where feasible; destructive actions only on explicit request behind a confirmation checklist.
- **Vetted tools over raw CLI**; improvised CLI is the fallback.
- **Reuse accumulated knowledge:** investigation skills read and update `docs/investigations/` rather than starting from zero.

## Before a skill is merged

- **The trigger:** write three ways a person might ask for it and one request that should not load it; check the `description` against each.
- **The body:** hand a fresh subagent a real task of this kind with nothing but the repo, and read what it did. Where it went wrong is what the skill is missing; a paragraph it never needed is cut.
- **Registered:** a row in the "Where to look" table in `AGENTS.md`; the commit message names the lesson or need it came from.
- **Names and paths it can check:** a type, member or file goes in backticks, never bare in prose, and a path is given from the repository root (`src/StarterApp.Application/Infrastructure/Worker`, never the partial Infrastructure/Worker), or from the skill's own folder for a file beside it (`reference/authoring-checklist.md`). `TeachingMaterialConventionTests` fails a name or path that resolves to nothing, a partial path included, so a derived project that prunes or moves the code learns which teaching files to rewrite.
- The limits and the full list are in [reference/authoring-checklist.md](reference/authoring-checklist.md).

## When skills multiply

Once two skills overlap, record `maturity` (stable/experimental) and `supersedes` under `metadata:` in the frontmatter (Claude Code ignores an unknown top-level field without a warning, and `metadata` is where a key of your own goes), and fold the loser's unique content into the winner before retiring it.

## Related skills

- `development-workflow` — the local workflow these conventions plug into
- `testing-strategy` — how convention tests are written and proven
