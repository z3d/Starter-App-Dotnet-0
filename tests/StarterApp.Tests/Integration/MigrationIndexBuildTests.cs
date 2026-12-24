using Dapper;
using DbUp.Engine;
using static StarterApp.Tests.Integration.MigratorTestSupport;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed class MigrationIndexBuildTests : IAsyncDisposable
{
    private const string TableScript = "0001_Expand_Table.sql";
    private const string IndexScript = "0002_Expand_CodeIndex.sql";
    private const string AfterScript = "0003_Expand_After.sql";

    private readonly ScratchDatabases _databases;

    public MigrationIndexBuildTests(ApiTestFixture fixture)
    {
        _databases = new ScratchDatabases(fixture);
    }

    public ValueTask DisposeAsync() => _databases.DisposeAsync();

    [Fact]
    public async Task AConcurrentBuildThatFailedPartWay_IsNeverJournalled_AndBuildsOnceTheOperatorDropsTheIndex()
    {
        var database = _databases.Create();
        SqlScript[] scripts =
        [
            new(TableScript, "CREATE TABLE codes (code int); INSERT INTO codes VALUES (1), (1), (2);"),
            new(IndexScript, DatabaseMigrationEngine.NoTransactionHeader + "\nCREATE UNIQUE INDEX CONCURRENTLY IF NOT EXISTS ix_codes_code ON codes (code);"),
            new(AfterScript, "CREATE TABLE after_index (id int);"),
        ];

        Assert.False(DatabaseMigrationEngine.MigrateDatabase(database, scripts), "the unique build over a duplicate should fail");
        Assert.False(await ScalarAsync<bool>(database, "SELECT indisvalid FROM pg_index WHERE indexrelid = 'ix_codes_code'::regclass"));
        await ExecuteAsync(database, "DELETE FROM codes WHERE ctid = (SELECT max(ctid) FROM codes WHERE code = 1)");

        bool refused;
        string log;
        using (var capture = new MigratorLogCapture())
        {
            refused = !DatabaseMigrationEngine.MigrateDatabase(database, scripts);
            log = capture.Text;
        }

        Assert.True(refused, "the migrator must refuse while an INVALID index is in the database");
        Assert.Equal([TableScript], await JournalAsync(database));
        Assert.False(await ScalarAsync<bool>(database, "SELECT to_regclass('after_index') IS NOT NULL"), "no script may run before the INVALID index is dropped");
        Assert.Contains("DROP INDEX CONCURRENTLY", log);
        Assert.Contains("ix_codes_code", log);

        await ExecuteAsync(database, "DROP INDEX CONCURRENTLY ix_codes_code");

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, scripts));
        Assert.Equal([TableScript, IndexScript, AfterScript], await JournalAsync(database));
        Assert.True(await ScalarAsync<bool>(database, "SELECT indisvalid FROM pg_index WHERE indexrelid = 'ix_codes_code'::regclass"));
    }

    [Fact]
    public async Task AnInvalidIndexLeftByHand_StopsTheRunBeforeAnyPendingScript()
    {
        var database = _databases.Create();
        SqlScript table = new(TableScript, "CREATE TABLE codes (code int); INSERT INTO codes VALUES (1), (1);");
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [table]));
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(database, "CREATE UNIQUE INDEX CONCURRENTLY ix_codes_by_hand ON codes (code)"));

        bool migrated;
        string log;
        using (var capture = new MigratorLogCapture())
        {
            migrated = DatabaseMigrationEngine.MigrateDatabase(database, [table, new SqlScript(AfterScript, "CREATE TABLE after_index (id int);")]);
            log = capture.Text;
        }

        Assert.False(migrated, "the migrator must refuse a database holding an INVALID index");
        Assert.Equal([TableScript], await JournalAsync(database));
        Assert.False(await ScalarAsync<bool>(database, "SELECT to_regclass('after_index') IS NOT NULL"), "the pending script ran although the database holds an INVALID index");
        Assert.Contains("ix_codes_by_hand", log, StringComparison.Ordinal);
        Assert.Contains("DROP INDEX", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunWaitingForTheMigrationLock_DoesNotHoldUpAConcurrentBuildInTheRunThatHoldsIt()
    {
        var database = _databases.Create();
        var options = Options(
            ("Migrator:LockTimeout", "00:00:02"),
            ("Migrator:StatementTimeout", "00:01:00"),
            ("Migrator:NoTransactionLockTimeout", "00:00:03"));
        SqlScript[] scripts =
        [
            new(TableScript, "CREATE TABLE codes (code int); INSERT INTO codes SELECT g FROM generate_series(1, 1000) g;"),
            new("0002_Expand_Pause.sql", "SELECT pg_sleep(3);"),
            new("0003_Expand_CodeIndex.sql", DatabaseMigrationEngine.NoTransactionHeader + "\nCREATE INDEX CONCURRENTLY ix_codes_code ON codes (code);"),
        ];
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [scripts[0]], options));

        var holder = Task.Run(() => DatabaseMigrationEngine.MigrateDatabase(database, scripts, options));
        await WaitUntilAsync(database, "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE datname = current_database() AND query LIKE 'SELECT pg_sleep(3)%' AND state = 'active')");
        var waiter = Task.Run(() => DatabaseMigrationEngine.MigrateDatabase(database, scripts, options));

        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.False(waiter.IsCompleted, "the second run must wait while the first holds the migration lock");

        Assert.True(await holder.WaitAsync(TimeSpan.FromSeconds(60)), "the run holding the lock must finish its concurrent build while the other run waits");
        Assert.True(await waiter.WaitAsync(TimeSpan.FromSeconds(60)), "the waiting run must find nothing to do");
        Assert.Equal([TableScript, "0002_Expand_Pause.sql", "0003_Expand_CodeIndex.sql"], await JournalAsync(database));
        Assert.True(await ScalarAsync<bool>(database, "SELECT indisvalid FROM pg_index WHERE indexrelid = 'ix_codes_code'::regclass"));
    }

    [Fact]
    public async Task AConcurrentBuild_WaitsUpToTheNoTransactionLockTimeout_PastTheLockTimeout()
    {
        var database = _databases.Create();
        var options = LongerNoTransactionWait();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript(TableScript, "CREATE TABLE busy (id int, note text); INSERT INTO busy VALUES (1, 'a');")], options));

        var migrated = await WhileTrafficHoldsATransactionAsync(database, "UPDATE busy SET note = 'b' WHERE id = 1", () => DatabaseMigrationEngine.MigrateDatabase(database,
        [
            new SqlScript(TableScript, "CREATE TABLE busy (id int, note text); INSERT INTO busy VALUES (1, 'a');"),
            new SqlScript(IndexScript, DatabaseMigrationEngine.NoTransactionHeader + "\nCREATE INDEX CONCURRENTLY ix_busy_note ON busy (note);"),
        ], options));

        Assert.True(migrated, "a concurrent build behind a transaction held past Migrator:LockTimeout should wait for it under Migrator:NoTransactionLockTimeout");
        Assert.Equal([TableScript, IndexScript], await JournalAsync(database));
        Assert.True(await ScalarAsync<bool>(database, "SELECT indisvalid FROM pg_index WHERE indexrelid = 'ix_busy_note'::regclass"));
    }

    [Fact]
    public async Task AScriptInATransaction_StillGivesUpAfterTheLockTimeout_WhenTheNoTransactionLimitIsLonger()
    {
        var database = _databases.Create();
        var options = LongerNoTransactionWait();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript(TableScript, "CREATE TABLE busy (id int);")], options));

        var migrated = await WhileTrafficHoldsATransactionAsync(database, "LOCK TABLE busy IN ACCESS EXCLUSIVE MODE", () => DatabaseMigrationEngine.MigrateDatabase(database,
        [
            new SqlScript(TableScript, "CREATE TABLE busy (id int);"),
            new SqlScript(IndexScript, "ALTER TABLE busy ADD COLUMN note text NULL;"),
        ], options));

        Assert.False(migrated, "a script in a transaction keeps Migrator:LockTimeout");
        Assert.Equal([TableScript], await JournalAsync(database));
    }

    [Fact]
    public void TheNoTransactionLockTimeout_IsReadFromConfiguration_DefaultsToTenMinutes_AndMustBePositive()
    {
        var property = typeof(MigrationSessionOptions).GetProperty("NoTransactionLockTimeout");
        Assert.True(property is not null, "MigrationSessionOptions has no NoTransactionLockTimeout");

        Assert.Equal(TimeSpan.FromMinutes(10), property.GetValue(MigrationSessionOptions.Default));
        Assert.Equal(TimeSpan.FromMinutes(10), property.GetValue(Options()));
        Assert.Equal(TimeSpan.FromSeconds(20), property.GetValue(Options(("Migrator:NoTransactionLockTimeout", "00:00:20"))));
        Assert.Equal(TimeSpan.FromSeconds(5), Options(("Migrator:NoTransactionLockTimeout", "00:00:20")).LockTimeout);

        Assert.Throws<InvalidOperationException>(() => Options(("Migrator:NoTransactionLockTimeout", "00:00:00")));
        Assert.Throws<InvalidOperationException>(() => Options(("Migrator:NoTransactionLockTimeout", "-00:00:01")));
    }

    private static MigrationSessionOptions LongerNoTransactionWait() => Options(
        ("Migrator:LockTimeout", "00:00:01"),
        ("Migrator:StatementTimeout", "00:01:00"),
        ("Migrator:NoTransactionLockTimeout", "00:00:20"));

    private static async Task<bool> WhileTrafficHoldsATransactionAsync(string database, string sql, Func<bool> migrate)
    {
        await using var dataSource = NpgsqlDataSource.Create(database);
        await using var traffic = await dataSource.OpenConnectionAsync();
        await using var transaction = await traffic.BeginTransactionAsync();
        await traffic.ExecuteAsync(sql, transaction: transaction);

        var migration = Task.Run(migrate);
        await Task.Delay(TimeSpan.FromSeconds(3));
        await transaction.CommitAsync();
        return await migration.WaitAsync(TimeSpan.FromSeconds(60));
    }

    private static async Task WaitUntilAsync(string database, string sql)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (!await ScalarAsync<bool>(database, sql))
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "timed out waiting for: " + sql);
            await Task.Delay(100);
        }
    }
}
