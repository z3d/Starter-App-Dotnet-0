namespace StarterApp.ServiceDefaults.Payloads;

// What a body holds of the memory budget while it arrives.
public sealed class PayloadArrival : IDisposable
{
    private readonly PayloadMemoryBudget _budget;
    private PayloadMemoryLane? _lane;
    private long _bytes;

    internal PayloadArrival(PayloadMemoryBudget budget) => _budget = budget;

    // False when too much is being read already. One body always fits, however small the budget.
    public bool Hold(long bytes)
    {
        var lane = _budget.LaneFor(bytes);
        var sofar = ReferenceEquals(lane, _lane) ? _bytes : 0;
        if (!lane.TryRead(sofar, bytes))
            return false;
        if (!ReferenceEquals(lane, _lane))
            _lane?.TryRead(_bytes, 0);
        (_lane, _bytes) = (lane, bytes);
        return true;
    }

    public void Dispose()
    {
        _lane?.TryRead(_bytes, 0);
        (_lane, _bytes) = (null, 0);
    }
}
