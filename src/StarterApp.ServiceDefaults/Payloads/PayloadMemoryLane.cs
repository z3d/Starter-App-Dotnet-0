namespace StarterApp.ServiceDefaults.Payloads;

// One part of the memory budget: room for what is arriving, and room in turn for what is being archived.
internal sealed class PayloadMemoryLane
{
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

    public PayloadMemoryLane(long bytes)
    {
        _forReading = bytes / ShareForReading;
        _forCaptures = bytes - _forReading;
    }

    public long HeldBytes => Interlocked.Read(ref _held);

    public bool TryRead(long sofar, long bytes)
    {
        lock (_lock)
        {
            var more = CostToRead(bytes) - CostToRead(sofar);
            if (more > 0 && _read + more > _forReading)
                return false;
            _read += more;
            return true;
        }
    }

    public async Task<IDisposable?> TakeAsync(long asked, bool neverWaits, TimeSpan? longest, CancellationToken cancellationToken)
    {
        var cost = Math.Min(asked, _forCaptures);
        Waiting waiting;
        lock (_lock)
        {
            if (neverWaits || (_line.Count == 0 && _held + cost <= _forCaptures))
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

    private long CostToRead(long bytes) => Math.Min(bytes * HeldWhileRead, _forReading);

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
