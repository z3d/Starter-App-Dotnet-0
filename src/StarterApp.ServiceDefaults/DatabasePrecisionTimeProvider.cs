namespace StarterApp.ServiceDefaults;

// PostgreSQL keeps microseconds; a finer tick (Linux's clock has them) would read back as another time.
public sealed class DatabasePrecisionTimeProvider : TimeProvider
{
    public static DatabasePrecisionTimeProvider Instance { get; } = new();

    private DatabasePrecisionTimeProvider()
    {
    }

    public override DateTimeOffset GetUtcNow() => ToStoredPrecision(System.GetUtcNow());

    public override TimeZoneInfo LocalTimeZone => System.LocalTimeZone;

    public static DateTimeOffset ToStoredPrecision(DateTimeOffset at) => at.AddTicks(-(at.Ticks % TimeSpan.TicksPerMicrosecond));
}
