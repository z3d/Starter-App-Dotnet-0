using System.Globalization;

namespace StarterApp.DbMigrator;

public sealed record MigrationSessionOptions(TimeSpan LockTimeout, TimeSpan StatementTimeout, TimeSpan NoTransactionLockTimeout)
{
    private static readonly TimeSpan DefaultNoTransactionLockTimeout = TimeSpan.FromMinutes(10);

    private readonly TimeSpan _lockTimeout = InRange(LockTimeout, nameof(LockTimeout));

    public TimeSpan LockTimeout
    {
        get => _lockTimeout;
        init => _lockTimeout = InRange(value, nameof(LockTimeout));
    }

    private readonly TimeSpan _statementTimeout = InRange(StatementTimeout, nameof(StatementTimeout));

    public TimeSpan StatementTimeout
    {
        get => _statementTimeout;
        init => _statementTimeout = InRange(value, nameof(StatementTimeout));
    }

    private readonly TimeSpan _noTransactionLockTimeout = InRange(NoTransactionLockTimeout, nameof(NoTransactionLockTimeout));

    public TimeSpan NoTransactionLockTimeout
    {
        get => _noTransactionLockTimeout;
        init => _noTransactionLockTimeout = InRange(value, nameof(NoTransactionLockTimeout));
    }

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

        // A bare number parses as days, so "5" would be a five-day wait.
        return value.Contains(':', StringComparison.Ordinal) && TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var parsed) && IsInRange(parsed)
            ? parsed
            : throw new InvalidOperationException($"{key} must be a time span from 1 millisecond to about 24 days, written with colons such as 00:00:05, not '{value}'.");
    }

    // PostgreSQL reads a timeout under a millisecond as 0, no limit, and refuses one over int.MaxValue milliseconds.
    private static bool IsInRange(TimeSpan value) => value >= TimeSpan.FromMilliseconds(1) && value.TotalMilliseconds <= int.MaxValue;

    private static TimeSpan InRange(TimeSpan value, string name) =>
        IsInRange(value) ? value : throw new ArgumentOutOfRangeException(name, value, "A migration timeout must be from 1 millisecond to int.MaxValue milliseconds.");
}
