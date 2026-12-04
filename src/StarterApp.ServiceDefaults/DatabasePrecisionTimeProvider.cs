namespace StarterApp.ServiceDefaults;

// PostgreSQL keeps microseconds; a finer tick (Linux's clock has them) would read back as another time.
// The wall clock can step backwards when the host corrects it (WSL2 and VMs do, many times an hour under load), and a change
// dated before the one it follows is refused, so this clock never goes back: through a step it holds the latest time it gave.
public sealed class DatabasePrecisionTimeProvider : TimeProvider
{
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
            if (now <= latest)
                return new DateTimeOffset(latest, TimeSpan.Zero);
            if (Interlocked.CompareExchange(ref _latestTicks, now, latest) == latest)
                return new DateTimeOffset(now, TimeSpan.Zero);
        }
    }

    public override TimeZoneInfo LocalTimeZone => System.LocalTimeZone;

    public static DateTimeOffset ToStoredPrecision(DateTimeOffset at) => at.AddTicks(-(at.Ticks % TimeSpan.TicksPerMicrosecond));
}
