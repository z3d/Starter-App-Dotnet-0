# Nothing stopped new production code from reading an enum with Enum.TryParse

- **Found:** 2026-12-25
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-25

The decision of 21 December 2026 says a value parsed by hand goes through `EnumNamesMiddleware.TryReadName`, never `Enum.TryParse`, but only the text said so. Found in a derived product, where a handler still read a stored value with `Enum.TryParse` after taking the middleware. Nothing under `src/` here did.

## What was wrong

A rule with no test. `Enum.TryParse` and `Enum.Parse` read a number, a number in a string and a comma list, OR'd into one value, as well as a name, and the middleware only sees an enum bound from a request; one read from text anywhere else (a stored value, a setting, a file) had no guard. `HousekeepingConventionTests.ProductionCode_ReadsAnEnumByName_NeverWithEnumParse` now fails on either call in any file under `src/` except `EnumNamesMiddleware.cs`, and names the file and line. It first checks that it finds the call inside `EnumNamesMiddleware.cs`, so a scan that sees nothing fails too.

It failed with the sample's status route changed back to `Enum.TryParse<OrderStatus>` and a second line calling `System.Enum .Parse<DayOfWeek>`, naming both lines and not a comment that held the words, and passed with them removed. It is a scan of source text: an alias for `System.Enum`, or a call through reflection, gets past it.
