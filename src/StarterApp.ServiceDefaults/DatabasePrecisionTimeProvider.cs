namespace StarterApp.ServiceDefaults;

// PostgreSQL keeps microseconds; a finer tick (Linux's clock has them) would read back as another time.
// The wall clock steps back when the host corrects it (WSL2, VMs), so each call returns a later microsecond than any before it, up to MaxLead ahead of the clock.
public sealed class DatabasePrecisionTimeProvider : TimeProvider
{
    public static readonly TimeSpan MaxLead = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _source;
    private long _latestTicks;

    public static DatabasePrecisionTimeProvider Instance { get; } = new(System);

    internal DatabasePrecisionTimeProvider(TimeProvider source)
    {
        _source = source;
    }

    public override DateTimeOffset GetUtcNow()
    {
        var now = ToStoredPrecision(_source.GetUtcNow()).UtcTicks;
        while (true)
        {
            var latest = Interlocked.Read(ref _latestTicks);
            var next = now > latest || latest - now > MaxLead.Ticks ? now : latest + TimeSpan.TicksPerMicrosecond;
            if (Interlocked.CompareExchange(ref _latestTicks, next, latest) == latest)
                return new DateTimeOffset(next, TimeSpan.Zero);
        }
    }

    public override TimeZoneInfo LocalTimeZone => System.LocalTimeZone;

    public static DateTimeOffset ToStoredPrecision(DateTimeOffset at) => at.AddTicks(-(at.Ticks % TimeSpan.TicksPerMicrosecond));
}
