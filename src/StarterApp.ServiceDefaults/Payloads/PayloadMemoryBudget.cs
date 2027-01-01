namespace StarterApp.ServiceDefaults.Payloads;

// The memory that all captures of the process may hold together. Anybody may send many large bodies at once, before sign-in, and a capture that runs out of memory loses its record. So a large body has its bytes here before it is read, and until its line is in the archive; one that does not fit is refused before anything is done with it.
// A small one is counted and never waits. Small is 4 KB: thousands of those fit beside a slow archive, and at 64 KB fifteen hundred at once did not.
public sealed class PayloadMemoryBudget
{
    public const int Large = 4 * 1024;

    // For each letter of a body: itself and its masked copy (2 bytes each, and a mask may be twice what it hides), the archive's line, where a quote is six letters (12 as text, 6 as the bytes it is written from and 6 as those sent), and the log's copy.
    public const int HeldForALetter = 40;

    // For each byte while it is read and while it waits: the buffer, which doubles as it grows, and the text made of it.
    private const int HeldWhileRead = 5;

    // Those that wait hold what they have read, so they have a share of their own, or they would keep each other from ever starting.
    private const int ShareForReading = 4;

    private readonly Lock _lock = new();
    private readonly LinkedList<Waiting> _line = [];
    private readonly long _forReading;
    private readonly long _forCaptures;
    private long _read;
    private long _held;

    public PayloadMemoryBudget(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytes);
        _forReading = bytes / ShareForReading;
        _forCaptures = bytes - _forReading;
    }

    // A quarter of what the process may use, which in a container is the container's.
    public static long DefaultBytes => Math.Max(64L << 20, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 4);

    // For a sink that is made without one: one for the process all the same.
    public static PayloadMemoryBudget Shared { get; } = new(DefaultBytes);

    public long HeldBytes => Interlocked.Read(ref _held);

    // Null when too much is being read already. One body always fits, however small the budget.
    public IDisposable? TryRead(int bytes)
    {
        lock (_lock)
        {
            var cost = Math.Min((long)bytes * HeldWhileRead, _forReading);
            if (_read + cost > _forReading)
                return null;
            _read += cost;
            return new Share(() =>
            {
                lock (_lock)
                    _read -= cost;
            });
        }
    }

    // In turn. Null when there was no room within `longest`; with none given it waits as long as it must.
    public async Task<IDisposable?> TakeAsync(int letters, TimeSpan? longest, CancellationToken cancellationToken)
    {
        var cost = Math.Min((long)letters * HeldForALetter, _forCaptures);
        Waiting waiting;
        lock (_lock)
        {
            if (letters < Large || (_line.Count == 0 && _held + cost <= _forCaptures))
            {
                _held += cost;
                return new Share(() => GiveBack(cost));
            }

            waiting = new Waiting(cost);
            _line.AddLast(waiting);
        }

        try
        {
            await waiting.Turn.Task.WaitAsync(longest ?? Timeout.InfiniteTimeSpan, cancellationToken);
            return new Share(() => GiveBack(cost));
        }
        catch (Exception ended) when (ended is TimeoutException or OperationCanceledException)
        {
            Leave(waiting);
            if (ended is TimeoutException)
                return null;
            throw;
        }
    }

    private void GiveBack(long cost)
    {
        lock (_lock)
        {
            _held -= cost;
            Next();
        }
    }

    private void Leave(Waiting waiting)
    {
        lock (_lock)
        {
            // Its turn may have come in the same moment.
            if (!_line.Remove(waiting))
                _held -= waiting.Cost;
            Next();
        }
    }

    private void Next()
    {
        while (_line.First is { } first && _held + first.Value.Cost <= _forCaptures)
        {
            _line.RemoveFirst();
            _held += first.Value.Cost;
            first.Value.Turn.SetResult();
        }
    }

    private sealed class Waiting(long cost)
    {
        public long Cost { get; } = cost;

        public TaskCompletionSource Turn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Share(Action giveBack) : IDisposable
    {
        private Action? _giveBack = giveBack;

        public void Dispose() => Interlocked.Exchange(ref _giveBack, null)?.Invoke();
    }
}
