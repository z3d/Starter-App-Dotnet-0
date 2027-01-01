# An issuer's name ending in a line break passed validation

- **Found:** 2026-12-28
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-28

Found by looking for a fault of a derived product, where a key ended in one.

## What was wrong

A .NET pattern's `$` also matches before a last line break, so `^[a-z][a-z0-9-]{0,31}$` took a name with one after it from a settings file or a variable, and no sign-in path names such an issuer. It ends in `\z` now. The test failed first ("No exception was thrown").

Every other pattern anchored at both ends under `src/` was read. The palette's name and the masked values already end in `\z`; the entity reference trims its value first; the masker's allow white space at the end on purpose, and the script file name comes from the build.
