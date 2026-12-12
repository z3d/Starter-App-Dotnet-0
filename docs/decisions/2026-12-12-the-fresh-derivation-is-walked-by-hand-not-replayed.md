# The fresh derivation path is proven by a recorded hand walk and the derived-project tests, not replayed in CI

- **Date:** 2026-12-12
- **Decided by:** the owner, on 12 December 2026
- **Status:** Accepted

A derivation's fresh path (copy, rename, the four decisions, the first module, the pruning, the teaching material) is proven by one recorded walk by hand, `docs/reviews/REVIEW-2026-12-12-trial-derivation.md`, whose every stall was fixed in the template or tracked, and by the derived-project tests (`[DerivedProjectFact]` and `[RenamedProjectFact]` in `DerivationConventionTests`, `DerivationRecordsConventionTests` and `ModuleConventionTests`, with `TeachingMaterialConventionTests`) running in each real derived project when it is made and every time it merges template commits.

Chosen against a script that replayed the walk in CI from recorded patches of the first module, the pruning and the teaching rewrite. It was built and run on 11 and 12 December 2026 and then removed by revert, so the history shows it was tried.

Why. The recordings stopped applying at the first merge that touched a file they patched (the session-encryption and two-issuer work), and keeping them current costs a re-walk with every such change. Real derivations of ten products have gone smoothly. What was worth keeping from the exercise is the hand walk and the template fixes it found, which stay.

**Re-add trigger:** a real derivation stalls on something the walk and the derived-project tests did not catch, or the sample is restructured so that pruning is a deletion list with nothing to record.
