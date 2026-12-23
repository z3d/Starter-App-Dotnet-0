# A status that changes is swept for a way out of its final states, or listed with the reason it is not

- **Date:** 2026-12-23
- **Decided by:** the owner (the check); delegated to Claude Code (its shape)
- **Status:** Accepted

`FinalStatusConventionTests` fails on a domain class with a status property that can change and no `IStatusTransitions<TStatus>` for it, unless `StatusesNotSwept` lists the property with a reason: it has no final status, or its adoption is open work and the reason names the tracker entry. A listed entry with no reason, or one whose class now implements the rule or is gone, fails too, so the list holds only what is true. A status is recognised by its type, an enum named `...Status` or `...State`; a status kept as a string, a flag or an enum with another name is not seen. The alternatives were leaving adoption to each merge, and a report outside the test suite, which nobody has to act on.

Why: the guard of 2026-12-08 (`2026-12-08-a-final-status-has-no-way-out.md`) looked only at classes that had taken the interface, so a derived project with none passed it having checked nothing. One had dozens of statuses and no implementer two weeks after taking the test.

A derived project meets this at its next merge from the template. It lists every status the test names, with one tracker entry behind them, then adopts the interface class by class, the ones that move money or grant access first. `StatusesNotSwept.cs` is the project's own file: keep its side in a merge.

**Re-add trigger:** None: the list is the way to leave a status out.
