# The root instruction file's byte budget counted carriage returns

- **Found:** 2026-12-15
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-15

## What was wrong

Found in review. `AgentInstructionConventionTests.RootInstructions_MustStayWithinTheAlwaysLoadedBudget` measured `AGENTS.md` by its size on disk. `.gitattributes` sets `* text=auto`, so a Windows checkout holds the file with CRLF line endings, one byte more a line, and a file inside the 24,000 budget on Linux could fail there. The test now counts the bytes that are not a carriage return. On 15 December 2026 `AGENTS.md` is 19,732 bytes over 139 lines, 4,268 under the budget; with CRLF it was counted as 19,871, so the test was not yet failing anywhere. `TheBudget_CountsTheSameBytes_WhateverLineEndingsTheCheckoutHas` failed before the fix.
