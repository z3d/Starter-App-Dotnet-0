# An aggregate with a status says which statuses are final, and a convention test sweeps every edge out of them

- **Date:** 2026-12-08
- **Decided by:** the owner (the guard); delegated to Claude Code (its shape)
- **Status:** Accepted

An aggregate whose status moves through a set of values implements `IStatusTransitions<TStatus>` (`src/StarterApp.SharedKernel/Abstractions/`): `IsFinal(status)` names its final statuses and `CanTransition(from, to)` is the rule its own status change calls. `FinalStatusConventionTests` finds every implementer in the production assemblies by reflection, tries every pair from a final status to any status (itself included), and fails naming the type and the edge it allows. A transition table kept as a dictionary is exposed through a one-line `CanTransition` that looks it up, so a table and a predicate are swept the same way. `Order` implements it with `Delivered` and `Cancelled` final, and `OrderTests` now checks every pair of order statuses instead of eleven chosen ones. The alternatives were an attribute on the enum members, which the shared kernel's abstractions rule refuses as a concrete class and which still needs a way to find the rule, and a state-machine library, which is more than one rule needs.

Why: in a derived product a claim's transition table allowed `Paid` back to `Approved`. The ordinary approve endpoint moved a paid claim back, and the next payment run paid it a second time. Nothing in the template stopped a back-edge out of a final status; `Order` was safe only because its switch was written that way, and its test listed the cases someone thought of.

Built: the interface, the convention test with a self-test on made-up aggregates (a dictionary table with `Paid -> Approved`, a predicate that reopens a closed ticket, and a forward-only table that passes), and `Order`'s adoption. A product that implements nothing passes. A product adopts it at its next merge from the template by implementing the interface on each aggregate with a status and marking its final statuses there; until then its aggregates are not swept. Since 2026-12-23 a status that is not swept must be listed with a reason (`2026-12-23-a-status-that-changes-is-swept-or-listed.md`), so a product that implements nothing no longer passes.

**Re-add trigger:** an aggregate needs a final status that can be left (a reversal after payment, say): model the way back as a new forward status or a new record, never as an edge out of a final status, and record the exception here if the owner decides otherwise.
