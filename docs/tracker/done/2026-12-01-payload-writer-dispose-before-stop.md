# The payload writer threw ObjectDisposedException when stopped after it was disposed

- **Found:** 2026-12-01
- **Who can move it:** an agent
- **Waits on:** nothing
- **Done:** 2026-12-01

`PayloadCaptureBackgroundWriter.StoppedAsync` threw `ObjectDisposedException` when the writer had been disposed first. The host's own order (stop, then dispose) was not affected; the throw was reproduced only in a test that disposes first.

## What was wrong

`Dispose` disposed the abandon token source. A later stop either registered its `Cancel` on an already cancelled shutdown token, which ran it at once on the disposed source, or let the drain read its `Token` for the next write; both threw. The writer now reads the token once when it is built, and its abandon callback ignores a source that is already disposed. `PayloadCaptureBackgroundTests.AWriterDisposedBeforeItIsStopped_StopsQuietly` failed both ways before the fix. Fixed in commit 2b71577.
