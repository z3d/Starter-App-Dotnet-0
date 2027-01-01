namespace StarterApp.ServiceDefaults.Payloads;

// The memory that all captures of the process may hold together. Anybody may send many large bodies at once, before sign-in, and a capture that runs out of memory loses its record. So a body has its bytes here as they arrive, and until its line is in the archive; one that does not fit is refused before anything is done with it.
// A small one is counted and never waits. Small is 4 KB: thousands of those fit beside a slow archive, and at 64 KB fifteen hundred at once did not.
// An ordinary one, under 64 KB, has room that no longer one can take: a few that send a megabyte slowly would else keep every ordinary change out.
public sealed class PayloadMemoryBudget
{
    public const int Large = 4 * 1024;
    public const int Ordinary = 64 * 1024;

    // For each letter of a body: itself and its masked copy (2 bytes each, and a mask may be twice what it hides), the archive's line, where a quote is six letters (12 as text, 6 as the bytes it is written from and 6 as those sent), and the log's copy.
    public const int HeldForALetter = 40;

    private const int ShareForOrdinary = 4;

    private readonly PayloadMemoryLane _ordinary;
    private readonly PayloadMemoryLane _long;

    public PayloadMemoryBudget(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytes);
        _ordinary = new PayloadMemoryLane(bytes / ShareForOrdinary);
        _long = new PayloadMemoryLane(bytes - (bytes / ShareForOrdinary));
    }

    // A quarter of what the process may use, which in a container is the container's.
    public static long DefaultBytes => Math.Max(64L << 20, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 4);

    // For a sink that is made without one: one for the process all the same.
    public static PayloadMemoryBudget Shared { get; } = new(DefaultBytes);

    public long HeldBytes => _ordinary.HeldBytes + _long.HeldBytes;

    // For a body that is arriving: it holds what has come so far, and not what it says will come.
    public PayloadArrival Read() => new(this);

    // In turn. Null when there was no room within `longest`; with none given it waits as long as it must.
    public Task<IDisposable?> TakeAsync(int letters, TimeSpan? longest, CancellationToken cancellationToken) =>
        LaneFor(letters).TakeAsync((long)letters * HeldForALetter, letters < Large, longest, cancellationToken);

    internal PayloadMemoryLane LaneFor(long bytes) => bytes < Ordinary ? _ordinary : _long;
}
