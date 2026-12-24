namespace StarterApp.Tests.Infrastructure.Migrator;

public class MigrationTimeoutSettingTests
{
    public static TheoryData<string, string> OutOfRange => new()
    {
        { "Migrator:LockTimeout", "00:00:00.0009" },
        { "Migrator:StatementTimeout", "00:00:00.0009" },
        { "Migrator:NoTransactionLockTimeout", "00:00:00.0009" },
        { "Migrator:LockTimeout", "24.20:31:23.648" },
        { "Migrator:StatementTimeout", "24.20:31:23.648" },
        { "Migrator:NoTransactionLockTimeout", "24.20:31:23.648" },
        { "Migrator:LockTimeout", "30.00:00:00" },
        { "Migrator:StatementTimeout", "30.00:00:00" },
        { "Migrator:NoTransactionLockTimeout", "30.00:00:00" },
        { "Migrator:LockTimeout", "00:00:00" },
        { "Migrator:StatementTimeout", "-00:00:01" },
        { "Migrator:NoTransactionLockTimeout", "00:00:00" },
        { "Migrator:NoTransactionLockTimeout", "-00:00:01" },
        { "Migrator:NoTransactionLockTimeout", "ten minutes" },
        { "Migrator:LockTimeout", "5" },
        { "Migrator:StatementTimeout", "15" },
    };

    [Theory]
    [MemberData(nameof(OutOfRange))]
    public void ATimeoutOutsideOneMillisecondToIntMaxValueMilliseconds_IsRefused_NamingItsKey(string key, string value)
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => Read((key, value)));
        Assert.Contains(key, refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Migrator:LockTimeout")]
    [InlineData("Migrator:StatementTimeout")]
    [InlineData("Migrator:NoTransactionLockTimeout")]
    public void OneMillisecondAndIntMaxValueMilliseconds_AreAccepted(string key)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(1), ValueOf(Read((key, "00:00:00.001")), key));
        Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), ValueOf(Read((key, "24.20:31:23.647")), key));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    public void OptionsBuiltInCode_RefuseATimeoutPostgreSqlWouldReadAsNoLimit(int lockTicks, int statementTicks)
    {
        var lockTimeout = lockTicks == 1 ? TimeSpan.FromSeconds(5) : TimeSpan.FromTicks(lockTicks * 5000);
        var statementTimeout = statementTicks == 1 ? TimeSpan.FromMinutes(15) : TimeSpan.FromTicks(statementTicks * 5000);

        Assert.Throws<ArgumentOutOfRangeException>(() => new MigrationSessionOptions(lockTimeout, statementTimeout));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MigrationSessionOptions(TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(15), TimeSpan.FromMilliseconds((double)int.MaxValue + 1)));
    }

    [Fact]
    public void OptionsCopiedWithANewValue_AreRangeCheckedToo()
    {
        var tooLong = TimeSpan.FromMilliseconds((double)int.MaxValue + 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => MigrationSessionOptions.Default with { LockTimeout = TimeSpan.Zero });
        Assert.Throws<ArgumentOutOfRangeException>(() => MigrationSessionOptions.Default with { StatementTimeout = TimeSpan.FromTicks(-1) });
        Assert.Throws<ArgumentOutOfRangeException>(() => MigrationSessionOptions.Default with { NoTransactionLockTimeout = tooLong });
        Assert.Equal(TimeSpan.FromSeconds(1), (MigrationSessionOptions.Default with { LockTimeout = TimeSpan.FromSeconds(1) }).LockTimeout);
        Assert.Equal(MigrationSessionOptions.Default, MigrationSessionOptions.Default with { LockTimeout = TimeSpan.FromSeconds(5) });
    }

    private static MigrationSessionOptions Read(params (string Key, string Value)[] settings) =>
        MigrationSessionOptions.From(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(setting => setting.Key, setting => (string?)setting.Value))
            .Build());

    private static TimeSpan ValueOf(MigrationSessionOptions options, string key)
    {
        var property = typeof(MigrationSessionOptions).GetProperty(key["Migrator:".Length..]);
        Assert.True(property is not null, $"MigrationSessionOptions has no value for {key}");
        return (TimeSpan)property.GetValue(options)!;
    }
}
