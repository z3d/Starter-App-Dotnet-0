---
name: removal-on-merit
description: Decides what code to keep, add or delete in a codebase that agents write and maintain, by whether a case can be reached and what happens when it is hit, never by who wrote the code or how rare the case is. Use before handing over any change, for the three questions over the files it touched; when simplifying, refactoring, cleaning up or removing "dead" or "unnecessary" code; when asked to apply YAGNI or to reduce over-engineering; when reviewing a diff that deletes edge-case handling, validation, retries, fallbacks or tests; and when deciding which edge cases new code should handle. Gives the three questions to answer before a removal, a decision checklist, the removal note (Removed, Scenario, Behaviour now, Evidence) and keep-versus-delete examples from this repository.
user-invocable: false
---

# Removal on Merit

## Why the old rule changed

YAGNI ("you aren't gonna need it") was mostly an argument about cost. Writing and testing code was expensive, so leaving out a rare case was a fair trade. Agents write and test code for almost nothing, so that trade no longer holds for a case that will happen. The cost of carrying code has not fallen: every branch is still read, reviewed and reasoned about by the next agent, and code that looks used gets copied. Both are true at once, so the question is never "is this cheap to write" or "is this rare". The question is whether the case can happen.

## The rules

1. **A speculative need and a rare case are different things.** A speculative need has no caller today: an abstraction, a setting or an extension point built for a future nobody has asked for. YAGNI still applies to it. A rare case has a path to it today. A case that happens in 1% of requests is a requirement, and handling it is correctness, not over-engineering.
2. **Who wrote the code is not evidence.** Code is never suspect, and never protected, because an agent or a person wrote it, or because it is old or new. Judge what it does.
3. **Answer three questions before removing any handling.**
   - Can the case be reached? Trace the callers, the inputs, the data a deployed database may hold, the git history (`git log -S'<name>'`) and the tracker and decision files the history names. Search `docs/decisions/` and the frozen `docs/DECISIONS.md` for the member's name too: a fallback that looks accidental may be a recorded decision.
   - What happens when it is hit with the handling gone? Name the answer a person or a caller gets.
   - Does the handling hide the main path or mask a failure?
4. **Delete these.** A fallback that swallows an error and then reports success or gives an answer that may be wrong. A guard against a state the types, the database constraints or the callers make impossible. A compatibility shim for something that never shipped. An abstraction built for a future with no caller. Prefer a loud failure to a quiet recovery: a quiet recovery is kept only when the person or caller still gets a true answer and the failure is logged. Production code that only tests read handles no case: it moves into the tests.
5. **Every removal carries a removal note** (below) in the commit message. If the removal needs a passing test deleted or weakened, it is a decision to stop supporting a real scenario. Stop and ask the person. Never fold it into a cleanup.
6. **If you cannot establish whether a case can be reached, keep the code** and record the question as a tracker entry in `docs/tracker/open/`, with where you looked.
7. **New code meets the same standard.** Handle and test the edge cases that can be reached. Leave out the speculative ones, and do not add a setting or an interface for a caller that does not exist.

## When it runs

- **On every change, over what the change touched.** Before a change is handed over, its author answers the three questions of rule 3 for the handling in the files the change added or edited, and for nothing else. This is the three questions, not the checklist below, and no sweep of the rest of the repository. What fails them is removed in the same change with its removal note, and the hand-over says what was removed, or "nothing to remove" (`AGENTS.md`, "Running a task"). It is the author's habit: no hook blocks a commit on it.
- **Over the whole repository, at set points.** The checklist below, across every project: when a derived project takes the template, after its pruning (`.claude/skills/derivation/SKILL.md`), and in this repository after any change that removes a feature or a caller, because what served only that feature or caller has no path to it any more. What the run cannot settle goes to the tracker (rule 6).
- **When asked,** as before.

## Checklist

1. Name the scenario the code handles in one sentence. If you cannot, read more before deciding.
2. Decide which kind it is: a case with a path to it today, or a need with no caller.
3. For a case with a path, answer the three questions and write the answers down.
4. Check whether a test covers it. A passing test that must change means stop and ask (rule 5).
5. Keep, delete, or keep and record the question. Reaching no answer is "keep and record".
6. Write the removal note before the commit, one for each scenario dropped.

## The removal note

```text
Removed: <the code, by file and member>
Scenario: <the case it handled, and how it could be reached>
Behaviour now: <what the person or caller gets when it happens>
Evidence: <the callers traced, the search run, the commit or tracker entry read>
```

A removal whose scenario cannot be reached says so under Scenario and gives the proof under Evidence. A change that drops several scenarios carries several notes.

## What this skill does not override

- The template keeps a seam with one implementation as teaching material, and a derived project removes it at its first module unless a module uses it (`.claude/rules/backend.md`, `docs/DERIVATION-PRUNING.md`).
- A recorded decision is reversed only on its re-add trigger (`.claude/rules/recorded-decisions.md`).
- Convention tests and the tests that pin a decision are strengthened, never removed (`.claude/skills/testing-strategy/reference/test-worth.md`).

## Depth

| Topic | Reference |
|---|---|
| Keep-versus-delete examples from this repository, each with its three answers | [reference/examples.md](reference/examples.md) |

## Related skills

- `testing-strategy` — whether a test is worth having, and why a weak one is strengthened
- `architecture-review` — the audit that looks for dead code and reports it
- `skill-authoring` — turning a finding from a cleanup into a test or a rule
