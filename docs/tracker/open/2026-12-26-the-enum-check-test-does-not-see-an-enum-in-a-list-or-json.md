# The enum check test does not see an enum kept in a list, in JSON or inside another type

- **Found:** 2026-12-26
- **Who can move it:** an agent, once a type here is stored in one of these ways
- **Waits on:** nothing

Found by the second agent's review of `EnumColumnConstraintTests`. No column here has any of these shapes, so nothing is unguarded today.

## What is seen

The test finds an enum mapped to a text column as a property, in an owned or a complex type, in a second table of the same entity, or in a second context (`EveryWayAContextMapsAnEnumToText_IsFound`). It says nothing about a list of enums in an array column, an enum inside a JSON column, a value object whose converter writes an enum's name, a `string` property the code fills from an enum, or a context the API does not register. The list and the JSON need another form of check than `column IN (...)`, so the first one to appear needs the test widened with it.
