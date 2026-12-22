using System.Globalization;

namespace StarterApp.DbMigrator;

public sealed record MigrationSessionOptions(TimeSpan LockTimeout, TimeSpan StatementTimeout, TimeSpan NoTransactionLockTimeout)
{
    private static readonly TimeSpan DefaultNoTransactionLockTimeout = TimeSpan.FromMinutes(10);

    public MigrationSessionOptions(TimeSpan lockTimeout, TimeSpan statementTimeout)
        : this(lockTimeout, statementTimeout, DefaultNoTransactionLockTimeout)
    {
    }

    public static MigrationSessionOptions Default { get; } = new(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(15));

    public static MigrationSessionOptions From(IConfiguration configuration) => new(
        Read(configuration, "Migrator:LockTimeout", Default.LockTimeout),
        Read(configuration, "Migrator:StatementTimeout", Default.StatementTimeout),
        Read(configuration, "Migrator:NoTransactionLockTimeout", Default.NoTransactionLockTimeout));

    private static TimeSpan Read(IConfiguration configuration, string key, TimeSpan fallback)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        // PostgreSQL reads a timeout under a millisecond as 0, no limit, and refuses one over int.MaxValue milliseconds.
        return TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var parsed) && parsed >= TimeSpan.FromMilliseconds(1) && parsed.TotalMilliseconds <= int.MaxValue
            ? parsed
            : throw new InvalidOperationException($"{key} must be a time span from 1 millisecond to about 24 days, such as 00:00:05, not '{value}'.");
    }
}
