# A hand-over names its riskiest parts, who wrote the test for a fix, and what was removed

- **Date:** 2026-12-15
- **Decided by:** the owner, on 15 December 2026
- **Status:** Accepted

The owner decided two practices on 15 December 2026, and asked whether removal on merit should run more often; the third is the answer built here. All three are rules for the agents doing the work, and each shows in the hand-over: the commit body and the closing report in this repository, the pull request description in a project that uses pull requests.

## The riskiest parts are named

A hand-over says, beside what was run and what was not, the two or three places a reviewer should read first and why (money movement, access control, a migration on a table with data, a deploy or infrastructure change, concurrency), and what can be undone and what cannot. Review depth follows risk: those places are read line by line and the rest in proportion.

The alternative was to leave the reviewer to find them. A change arrives as a flat list of files, and a reviewer who gives each the same attention gives the one that moves money the same as the one that renames a variable. The author knows which is which and is the cheapest one to say so.

The rule is one bullet in `AGENTS.md` ("Running a task"), because every session hands work over and nothing narrower loads at that moment. This repository has no pull request template and no skill that writes descriptions, so none was added; a project that has one puts the section there. No test checks it: no existing test reads a description's sections, and a commit body is not something the suite sees.

## Review depth follows risk, in two tiers

Later the same day the owner asked for "review depth follows risk" to be made concrete, with agents as the reviewers, and only as far as the removal-on-merit skill's own three questions allow. A change is high risk when it touches a path on one short list, or does something a rollback cannot undo; every other change is ordinary. The list is the `paths:` of `.claude/rules/high-risk-changes.md`: migrations and database roles, identity and sessions, owner and tenant access control, the AppHost, the CI and deploy workflows, the images. An ordinary change gets its author's read of the diff, the scoped removal questions and the gate. A high-risk change also gets its test from a second agent with no fallback, a review and an attempt to break it by an agent that has not seen the author's reasoning, the Aspire and browser suites the push gate leaves out, and evidence for its kind (a migration run over rows, the publish output read, a workflow's run read).

It is a path-scoped rule and not text in `AGENTS.md` or a skill because the list is a list of paths: the harness loads the rule when a session reads a file under one of them, so it costs nothing in a session that touches none, and `AgentInstructionConventionTests.RulePaths_MustEachMatchAFileInTheTree` already fails a path that a move has left pointing at nothing.

What the three questions left out, each because nothing in this repository would call it today:

- **A third tier.** No change here would be treated differently in a middle tier from one of the two.
- **The full gate run by an agent other than the author.** `.githooks/pre-push` runs it on every push whoever pushes, refuses the push when it fails, and CI runs it again on the commit. Who starts it does not change its answer. What the author's push does leave out, the Aspire and browser suites, is asked for by name instead. Would justify it: a project with no push gate and no CI on the branch.
- **A money rule's evidence, and money paths.** The template moves no money. The rule says in one sentence that a derived project adds its paths and "a worked example in figures"; nothing more was built.
- **A script that computes the tier, a label, a code owners file, a convention test over a risk map.** An agent reads the list and the diff. This repository pushes to main with no pull request to label and no reviewers to assign, and the only machine check with a caller is the one the rule file already gets. Would justify one: a project whose authors or reviewers keep putting changes in the wrong tier, shown by review findings landing in changes handed over as ordinary.
- **A separate "try to break it" agent or skill.** The branch review workflow and its reviewer agents exist; the rule briefs the same reviewer to attack the change after reading it.

The second-author rule below was not relaxed for ordinary changes: a second agent is still the default for any fix, and the author-first route is the fallback for an ordinary change only.

## The test for a fix is not written by the agent that wrote the fix

When one agent writes both, the same misunderstanding sits in the code and in its test, and the test proves nothing. For a defect fix or a new business rule, the test is written from the rule's statement by a second agent that has not seen the fix's diff, and is seen to fail on the code before the fix and to pass after. Where no second agent is available, the author writes the test first, sees it fail, and says in the hand-over that one agent wrote both.

The alternative was the rule the repository already had, that a test is seen to fail once. That shows the test can fail; it does not show that the test and the code are two readings of the rule and not one reading written twice.

The rule, and how to brief the second agent, is in `.claude/skills/testing-strategy/reference/test-worth.md`, beside "It must be able to fail", which it extends.

## Removal on merit runs on every change and, at set points, over the whole repository

Until now the skill ran when someone asked. Now the author of any change answers the skill's three questions over the files the change added or edited, before handing it over, and the hand-over says what was removed or "nothing to remove". The full procedure runs over the whole repository when a derived project takes the template, and in this repository after any change that removes a feature or a caller.

The alternatives were to leave it on request, or to run the full procedure on every change. On request, unreachable handling piles up between runs and is copied in the meantime, since code that looks used is taken as a pattern. The full procedure on every change costs a trace through the repository for a change of ten lines, and would soon be skipped. The three questions over the diff are cheap enough to be a habit, and the whole-repository run is kept for the two moments when callers disappear in bulk. It is not a hook: a hook cannot judge whether a case can be reached, and one that blocks a commit on a judgment gets worked around.

The two modes are in `.claude/skills/removal-on-merit/SKILL.md` ("When it runs"), and the derivation skill names the whole-repository run after pruning.

**Re-add trigger:** a second agent proving unavailable in most runs, so that "one agent wrote both" becomes the usual hand-over (then the harness, not the rule, is what to change); the per-change removal questions reporting "nothing to remove" on every change for a quarter while a whole-repository run still finds removals (then the per-change mode is not seeing what it should and is redesigned); or hand-overs whose named riskiest parts are not where review findings land, or findings that keep landing in changes handed over as ordinary (then the path list is revised, and a computed tier is considered).
