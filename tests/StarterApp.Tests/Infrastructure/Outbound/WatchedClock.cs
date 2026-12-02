using Microsoft.Extensions.Time.Testing;

namespace StarterApp.Tests.Infrastructure.Outbound;

// A fake clock that also records every timer armed on it, so a test can advance to exactly what the pipeline is waiting for.
public sealed class WatchedClock : FakeTimeProvider
{
    private readonly object _gate = new();
    private readonly List<TimeSpan> _armed = [];
    private readonly DateTimeOffset _start;

    public WatchedClock()
    {
        _start = GetUtcNow();
    }

    public TimeSpan Elapsed => GetUtcNow() - _start;

    public int ArmedCount
    {
        get
        {
            lock (_gate)
                return _armed.Count;
        }
    }

    public int ArmedOtherThan(params TimeSpan[] except)
    {
        lock (_gate)
            return _armed.Count(due => !except.Contains(due));
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Armed(dueTime);
        return new Watched(this, base.CreateTimer(callback, state, dueTime, period));
    }

    // The first timer armed at or after index whose due time is not one of the given ones; waits for it in real time.
    public async Task<TimeSpan> NextArmedAsync(int index, params TimeSpan[] except)
    {
        var deadline = DateTime.UtcNow + Waits.Real;
        while (DateTime.UtcNow < deadline)
        {
            lock (_gate)
            {
                for (var i = index; i < _armed.Count; i++)
                {
                    if (!except.Contains(_armed[i]))
                        return _armed[i];
                }
            }
            await Task.Delay(1);
        }
        throw new TimeoutException($"No timer other than {string.Join(", ", except)} was armed after timer {index} within {Waits.Real}.");
    }

    private void Armed(TimeSpan dueTime)
    {
        if (dueTime == Timeout.InfiniteTimeSpan)
            return;
        lock (_gate)
            _armed.Add(dueTime);
    }

    private sealed class Watched(WatchedClock clock, ITimer inner) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            clock.Armed(dueTime);
            return inner.Change(dueTime, period);
        }

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
