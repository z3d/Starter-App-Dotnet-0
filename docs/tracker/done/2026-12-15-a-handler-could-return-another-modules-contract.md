# A handler could return another module's contract type as its result

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. `CqrsConventionTests.Queries_ReturnReadModels_AndCommands_ReturnDtos` lets a module's handler return a record from `Contracts/` in place of a ReadModel or a Dto. Its comment said "its own contract record", but the check asked only whether the result was in some module's `Contracts/`, so a handler in one module, or one outside every module, could return another module's contract as its own result and tie its route to that module's shape. The check now also requires the request to belong to the module that owns the contract. The template has no module of its own, so nothing in it changed; `ModuleRuleProofTests.TheResultTypeRule_AdmitsAModulesOwnContract_AndFailsAnotherModulesAndOneReturnedFromOutside` runs the rule over the synthetic modules and failed with the old check.
