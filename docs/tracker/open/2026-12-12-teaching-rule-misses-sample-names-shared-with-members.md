# The teaching material rule does not flag `Order` or `Product` in a code block once the sample is gone

- **Found:** 2026-12-12
- **Who can move it:** an agent
- **Waits on:** nothing

Seen in the trial derivation (`docs/reviews/REVIEW-2026-12-12-trial-derivation.md`, stall S27). `TeachingMaterialConventionTests` lists a stale name only when no assembly the tests load has a type or member of that name. `Order` is a LINQ member (`.Order(...)`) and `Product` resolves through other assemblies, so a skill or exemplar that keeps the sample's `Order` or `Product` in a C# block passes after pruning; the trial found and rewrote its two cases (`data-access/reference/migrations.md`, `ddd-implementation/reference/model-shapes.md`) by reading, not by the test. A derived-project fact that fails a teaching file naming a sample type (`DerivationConventionTests.IsSampleTypeName`) outside a member call would close it; not built yet.
