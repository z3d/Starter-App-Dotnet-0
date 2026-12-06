using Microsoft.Extensions.Time.Testing;

namespace StarterApp.Tests.Infrastructure.Outbound;

// A fake clock that also records every timer armed on it, so a test can advance to exactly what the pipeline is waiting for.
public sealed class WatchedClock : FakeTimeProvider
{
    private readonly object _gate = new();
    private readonly List<TimeSpan> _armed = [];
    private readonly List<(int Index, TimeSpan[] Except, TaskCompletionSource<TimeSpan> Found)> _awaited = [];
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
        var timer = new Watched(this, base.CreateTimer(callback, state, dueTime, period));
        Armed(dueTime);
        return timer;
    }

    // The first timer armed at or after index whose due time is not one of the given ones.
    public async Task<TimeSpan> NextArmedAsync(int index, params TimeSpan[] except)
    {
        var found = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (FirstArmed(index, except) is { } due)
                found.SetResult(due);
            else
                _awaited.Add((index, except, found));
        }
        await Waits.For(found.Task, () => $"a timer other than {string.Join(", ", except)} to be armed after timer {index}");
        return await found.Task;
    }

    private TimeSpan? FirstArmed(int index, TimeSpan[] except)
    {
        for (var i = index; i < _armed.Count; i++)
        {
            if (!except.Contains(_armed[i]))
                return _armed[i];
        }
        return null;
    }

    private void Armed(TimeSpan dueTime)
    {
        if (dueTime == Timeout.InfiniteTimeSpan)
            return;
        lock (_gate)
        {
            _armed.Add(dueTime);
            foreach (var awaited in _awaited.ToList())
            {
                if (FirstArmed(awaited.Index, awaited.Except) is { } due)
                {
                    awaited.Found.SetResult(due);
                    _awaited.Remove(awaited);
                }
            }
        }
    }

    private sealed class Watched(WatchedClock clock, ITimer inner) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            var changed = inner.Change(dueTime, period);
            clock.Armed(dueTime);
            return changed;
        }

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
