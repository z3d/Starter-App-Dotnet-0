using Dapper;
using DbUp.Engine;
using static StarterApp.Tests.Integration.MigratorTestSupport;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed class MigrationEngineEdgeTests : IAsyncDisposable
{
    private const string TableScript = "0001_Expand_Table.sql";

    private readonly ApiTestFixture _fixture;
    private readonly ScratchDatabases _databases;

    public MigrationEngineEdgeTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _databases = new ScratchDatabases(fixture);
    }

    public ValueTask DisposeAsync() => _databases.DisposeAsync();

    [Fact]
    public async Task AConcurrentBuildStillRunningInAnotherSession_IsNotCalledFailed_AndTheRunWaitsForNoScript()
    {
        var database = _databases.Create();
        SqlScript table = new(TableScript, "CREATE TABLE busy (id int, note text); INSERT INTO busy VALUES (1, 'a');");
        SqlScript later = new("0002_Expand_Later.sql", "CREATE TABLE later (id int);");
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [table]));

        await using var dataSource = NpgsqlDataSource.Create(database);
        await using var traffic = await dataSource.OpenConnectionAsync();
        await using var transaction = await traffic.BeginTransactionAsync();
        await traffic.ExecuteAsync("UPDATE busy SET note = 'b' WHERE id = 1", transaction: transaction);
        var build = Task.Run(() => ExecuteAsync(database, "CREATE INDEX CONCURRENTLY ix_busy_note ON busy (note)"));
        await WaitUntilAsync(database, "SELECT EXISTS (SELECT 1 FROM pg_stat_progress_create_index p JOIN pg_class c ON c.oid = p.index_relid WHERE c.relname = 'ix_busy_note')");

        bool refused;
        string log;
        using (var capture = new MigratorLogCapture())
        {
            refused = !DatabaseMigrationEngine.MigrateDatabase(database, [table, later]);
            log = capture.Text;
        }

        await transaction.CommitAsync();
        await build;

        Assert.True(refused, "no script may run while another session's concurrent build is in progress");
        Assert.Equal([TableScript], await JournalAsync(database));
        Assert.Contains("being built", log, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP INDEX", log, StringComparison.Ordinal);
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [table, later]));
    }

    [Fact]
    public async Task TheInvalidIndexMessage_NamesTheIndexAsSqlCanUseIt()
    {
        var database = _databases.Create();
        SqlScript[] scripts =
        [
            new(TableScript, "CREATE TABLE codes (code int); INSERT INTO codes VALUES (1), (1);"),
            new("0002_Expand_CodeIndex.sql", DatabaseMigrationEngine.NoTransactionHeader + "\nCREATE UNIQUE INDEX CONCURRENTLY ix_codes_code ON codes (code);"),
        ];
        Assert.False(DatabaseMigrationEngine.MigrateDatabase(database, scripts));

        string log;
        using (var capture = new MigratorLogCapture())
        {
            Assert.False(DatabaseMigrationEngine.MigrateDatabase(database, scripts));
            log = capture.Text;
        }

        Assert.Contains("DROP INDEX CONCURRENTLY public.ix_codes_code", log, StringComparison.Ordinal);
        await ExecuteAsync(database, "DROP INDEX CONCURRENTLY public.ix_codes_code");
    }

    [Fact]
    public async Task AConcurrentBuild_KeepsItsWholeStatementTimeoutForTheBuild_AfterWaitingForLocks()
    {
        var database = _databases.Create();
        var options = Options(
            ("Migrator:LockTimeout", "00:00:01"),
            ("Migrator:StatementTimeout", "00:00:02"),
            ("Migrator:NoTransactionLockTimeout", "00:00:20"));
        SqlScript table = new(TableScript, "CREATE TABLE busy (id int, note text); INSERT INTO busy VALUES (1, 'a');");
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [table], options));

        await using var dataSource = NpgsqlDataSource.Create(database);
        await using var traffic = await dataSource.OpenConnectionAsync();
        await using var transaction = await traffic.BeginTransactionAsync();
        await traffic.ExecuteAsync("UPDATE busy SET note = 'b' WHERE id = 1", transaction: transaction);
        var migration = Task.Run(() => DatabaseMigrationEngine.MigrateDatabase(database,
            [table, new SqlScript("0002_Expand_NoteIndex.sql", DatabaseMigrationEngine.NoTransactionHeader + "\nCREATE INDEX CONCURRENTLY ix_busy_note ON busy (note);")], options));
        await Task.Delay(TimeSpan.FromSeconds(4));
        await transaction.CommitAsync();

        Assert.True(await migration.WaitAsync(TimeSpan.FromSeconds(60)), "a wait inside Migrator:NoTransactionLockTimeout must not spend the statement timeout");
        Assert.True(await ScalarAsync<bool>(database, "SELECT indisvalid FROM pg_index WHERE indexrelid = 'ix_busy_note'::regclass"));
    }

    [Theory]
    [InlineData("00:00:02", "00:00:20", "a statement over 00:01:02 ")]
    [InlineData("24.00:00:00", "10.00:00:00", "a statement over 24.20:31:23.6470000 ")]
    public void AFailedScriptOutsideATransaction_IsLoggedWithTheStatementLimitItRanUnder(string statementTimeout, string noTransactionLockTimeout, string expected)
    {
        var database = _databases.Create();
        var options = Options(
            ("Migrator:LockTimeout", "00:00:01"),
            ("Migrator:StatementTimeout", statementTimeout),
            ("Migrator:NoTransactionLockTimeout", noTransactionLockTimeout));

        string log;
        using (var capture = new MigratorLogCapture())
        {
            Assert.False(DatabaseMigrationEngine.MigrateDatabase(database,
            [
                new SqlScript(TableScript, "CREATE TABLE codes (code int);"),
                new SqlScript("0002_Expand_Broken.sql", DatabaseMigrationEngine.NoTransactionHeader + "\nCREATE INDEX CONCURRENTLY ix_codes_missing ON codes (missing);"),
            ], options));
            log = capture.Text;
        }

        Assert.Contains(expected, log, StringComparison.Ordinal);
        Assert.Contains("A lock wait over " + noTransactionLockTimeout, log, StringComparison.Ordinal);
    }

    // Every web host in the test process closes the static logger when it stops, whatever else is running.
    [Fact]
    public void ARunsLog_IsItsOwn_WhenTheProcessesLoggerIsClosedUnderIt()
    {
        var database = _databases.Create();
        var processes = Log.Logger;
        try
        {
            using var capture = new MigratorLogCapture();
            Log.Logger = Serilog.Core.Logger.None;

            Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript(TableScript, "CREATE TABLE codes (code int);")], Options()));

            Assert.Contains("Database migration applied 1 script(s)", capture.Text, StringComparison.Ordinal);
        }
        finally
        {
            Log.Logger = processes;
        }
    }

    [Fact]
    public void AFailedScriptInATransaction_IsLoggedWithTheStatementTimeoutAsSet()
    {
        var database = _databases.Create();
        var options = Options(("Migrator:LockTimeout", "00:00:01.0009"), ("Migrator:StatementTimeout", "00:00:02.0009"), ("Migrator:NoTransactionLockTimeout", "00:00:20"));

        string log;
        using (var capture = new MigratorLogCapture())
        {
            Assert.False(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript(TableScript, "CREATE TABLE broken (id nonexistent_type);")], options));
            log = capture.Text;
        }

        Assert.Contains("A lock wait over 00:00:01 or a statement over 00:00:02 ", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoRunsAtOnce_OnADatabaseThatDoesNotExistYet_BothSucceed()
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var database = _databases.Create();
            SqlScript[] scripts = [new(TableScript, "CREATE TABLE t (id int);")];
            using var start = new ManualResetEventSlim();
            var runs = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            {
                start.Wait();
                return DatabaseMigrationEngine.MigrateDatabase(database, scripts);
            })).ToArray();
            start.Set();

            var results = await Task.WhenAll(runs).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.All(results, Assert.True);
            Assert.Equal([TableScript], await JournalAsync(database));
        }
    }

    [Fact]
    public async Task AJournalHoldingTheSameScriptUnderAnotherName_IsRefused_AndSaysTheNameChanged()
    {
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript("Old.Scripts." + TableScript, "CREATE TABLE t (id int);")]));

        string log;
        using (var capture = new MigratorLogCapture())
        {
            Assert.False(DatabaseMigrationEngine.MigrateDatabase(database,
                [new SqlScript("New.Scripts." + TableScript, "CREATE TABLE t (id int);"), new SqlScript("New.Scripts.0002_Expand_Later.sql", "CREATE TABLE later (id int);")]));
            log = capture.Text;
        }

        Assert.Equal(["Old.Scripts." + TableScript], await JournalAsync(database));
        Assert.False(await ScalarAsync<bool>(database, "SELECT to_regclass('later') IS NOT NULL"), "no script may run when the journal holds the build's script under another name");

        Assert.Contains("Old.Scripts." + TableScript, log, StringComparison.Ordinal);
        Assert.Contains("New.Scripts." + TableScript, log, StringComparison.Ordinal);
        Assert.Contains("renamed", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunLeavesNoConnectionOpenToTheDatabase()
    {
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database,
        [
            new SqlScript(TableScript, "CREATE TABLE t (id int, note text);"),
            new SqlScript("0002_Expand_NoteIndex.sql", DatabaseMigrationEngine.NoTransactionHeader + "\nCREATE INDEX CONCURRENTLY ix_t_note ON t (note);"),
            new SqlScript("0003_Expand_Later.sql", "CREATE TABLE later (id int);"),
        ]));

        var name = new NpgsqlConnectionStringBuilder(database).Database;
        await using var watcher = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = watcher.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE datname = $1");
        command.Parameters.AddWithValue(name!);
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    // The run that creates a database connects to the server's own database to do it; that connection is one more the run must not leave open.
    [Fact]
    public async Task ARunThatCreatesItsDatabase_LeavesNoConnectionOpenToTheServersOwnDatabase()
    {
        var database = _databases.Create();
        var name = new NpgsqlConnectionStringBuilder(database).Database;

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript(TableScript, "CREATE TABLE t (id int);")]));

        await using var watcher = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = watcher.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE datname = 'postgres' AND state = 'idle' AND query ILIKE $1");
        command.Parameters.AddWithValue($"create database \"{name}\"%");
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Theory]
    [InlineData("Migrator:LockTimeout", "00:00:00.0001")]
    [InlineData("Migrator:StatementTimeout", "00:00:00.0001")]
    [InlineData("Migrator:NoTransactionLockTimeout", "00:00:00.0001")]
    [InlineData("Migrator:LockTimeout", "30.00:00:00")]
    [InlineData("Migrator:StatementTimeout", "30.00:00:00")]
    [InlineData("Migrator:NoTransactionLockTimeout", "30.00:00:00")]
    public void ATimeoutPostgreSqlWouldReadAsNoLimitOrRefuse_IsRefusedWhenRead(string key, string value)
    {
        Assert.Throws<InvalidOperationException>(() => Options((key, value)));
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
