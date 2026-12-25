# The enum parse rule named Enum.Parse calls and offered only a reader that returns a bool

- **Found:** 2026-12-26
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-26

`HousekeepingConventionTests.ProductionCode_ReadsAnEnumByName_NeverWithEnumParse` refuses `Enum.TryParse` and `Enum.Parse` under `src/` and told the reader to use `EnumNamesMiddleware.TryReadName`. Found in a derived product, where the rule named dozens of `Enum.Parse` calls: each wants the value or an exception, some took a name in any case and some only the name as written, and the product had to write its own reader over `TryReadName` to keep each call as it was.

## What was wrong

The rule came without the reader most of its findings need. `EnumName` (`Infrastructure/Validation/EnumName.cs`, beside the middleware) now reads through `EnumNamesMiddleware.TryReadName`: `Read` takes one of the enum's names in any case, for a call that was `Enum.Parse(..., ignoreCase: true)`; `ReadExact` and `TryReadExact` take only the name as written, for a call that was case-sensitive. A number, a number in a string, a comma list, a name with a space before or after it and an unknown name are refused. `Read` and `ReadExact` throw `ArgumentException`, and `ArgumentNullException` for null, as `Enum.Parse` did for an unknown name and for null, so what catches or maps that exception still does. The rule's failure message and the conventions README name the three methods. The rule's one allowed file is still `EnumNamesMiddleware.cs`: `EnumName` holds no parse of its own.

`EnumNameTests` holds each method on both sides. It is new with the reader, so it was shown able to fail another way: with `Read` changed to call `Enum.Parse(..., ignoreCase: true)`, six of its cases failed (`1`, `99`, ` 1`, `Red,Green` and a name with a space on either side) and the convention test named the line in `EnumName.cs`; with the change taken out both passed.
