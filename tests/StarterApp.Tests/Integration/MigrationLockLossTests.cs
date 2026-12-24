using System.Diagnostics;
using System.Globalization;
using Dapper;
using DbUp.Engine;
using static StarterApp.Tests.Integration.MigratorTestSupport;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed class MigrationLockLossTests : IAsyncDisposable
{
    private const string TableScript = "0001_Expand_Table.sql";
    private const string SlowScript = "0002_Expand_Slow.sql";
    private const string AfterScript = "0003_Expand_After.sql";
    private const string FirstRun = "run-1";
    private const string SecondRun = "run-2";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly ApiTestFixture _fixture;
    private readonly ScratchDatabases _databases;

    public MigrationLockLossTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _databases = new ScratchDatabases(fixture);
    }

    public ValueTask DisposeAsync() => _databases.DisposeAsync();

    private string ServerConnectionString => new NpgsqlConnectionStringBuilder(_fixture.ConnectionString) { Database = "postgres" }.ConnectionString;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunThatLosesItsLockConnectionMidScript_AppliesNothingMoreAndFails_AndASecondRunWaitsThenAppliesOnlyWhatIsLeft(bool slowScriptOutsideATransaction)
    {
        var database = _databases.Create();
        var scripts = Scripts(slowScriptOutsideATransaction, sleepSeconds: 3);

        var first = RunAsync(database, FirstRun, scripts);
        var waited = Stopwatch.StartNew();
        while (await SlowStatementsRunningAsync(database) == 0)
        {
            Assert.False(first.IsCompleted, "the first run finished before its slow script was seen running");
            Assert.True(waited.Elapsed < Limit, $"the slow script was not running after {Limit}");
            await Task.Delay(50);
        }

        var terminated = await TerminateLockConnectionsAsync(database);
        Assert.True(terminated.Length > 0, "no connection other than the one running the slow script held the migration lock, so there was no lock connection to lose");

        var second = RunAsync(database, SecondRun, scripts);
        var mostSlowStatementsAtOnce = 0L;
        waited.Restart();
        while (!(first.IsCompleted && second.IsCompleted))
        {
            Assert.True(waited.Elapsed < Limit, $"the two runs had not both finished after {Limit}");
            mostSlowStatementsAtOnce = Math.Max(mostSlowStatementsAtOnce, await SlowStatementsRunningAsync(database));
            await Task.Delay(50);
        }

        var firstOutcome = await first;
        var secondOutcome = await second;
        var applied = await AppliedAsync(database);
        var journal = await JournalAsync(database);
        var seen = $"applied: [{applied}]; journal: [{string.Join(", ", journal)}]; {FirstRun} {firstOutcome}; {SecondRun} {secondOutcome}; most slow statements running at once: {mostSlowStatementsAtOnce}";

        Assert.True(mostSlowStatementsAtOnce <= 1, "the second run started the slow script while the first run's was still running. " + seen);
        Assert.True(applied is $"0002 by {FirstRun}, 0003 by {SecondRun}" or $"0002 by {SecondRun}, 0003 by {SecondRun}",
            "each script's effect must be there once, and the first run may apply nothing after the script it lost the lock under. " + seen);
        Assert.True(journal.SequenceEqual([TableScript, SlowScript, AfterScript]), "the journal must hold each script once. " + seen);
        Assert.True(firstOutcome.Returned is not true, "the run that lost its lock connection must not report success. " + seen);
        Assert.True(secondOutcome.Returned is true, "the second run must succeed. " + seen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoRunsStartedAtTheSameMoment_WithNoLockLost_ApplyEveryScriptOnce_AndBothSucceed(bool slowScriptOutsideATransaction)
    {
        var database = _databases.Create();
        var scripts = Scripts(slowScriptOutsideATransaction, sleepSeconds: 1);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = RunAsync(database, FirstRun, scripts, start.Task);
        var second = RunAsync(database, SecondRun, scripts, start.Task);
        start.SetResult();
        var outcomes = await Task.WhenAll(first, second).WaitAsync(Limit);

        var applied = await AppliedAsync(database);
        var journal = await JournalAsync(database);
        var seen = $"applied: [{applied}]; journal: [{string.Join(", ", journal)}]; {FirstRun} {outcomes[0]}; {SecondRun} {outcomes[1]}";

        Assert.True(applied is $"0002 by {FirstRun}, 0003 by {FirstRun}" or $"0002 by {SecondRun}, 0003 by {SecondRun}",
            "one run must apply every script, once. " + seen);
        Assert.True(journal.SequenceEqual([TableScript, SlowScript, AfterScript]), "the journal must hold each script once. " + seen);
        Assert.True(outcomes.All(outcome => outcome.Returned is true), "both runs must succeed. " + seen);
    }

    private static SqlScript[] Scripts(bool slowScriptOutsideATransaction, int sleepSeconds) =>
    [
        new(TableScript, "CREATE TABLE applied (script text NOT NULL, run text NOT NULL DEFAULT current_setting('application_name'));"),
        new(SlowScript, (slowScriptOutsideATransaction ? DatabaseMigrationEngine.NoTransactionHeader + "\n" : "")
            + string.Create(CultureInfo.InvariantCulture, $"SELECT pg_sleep({sleepSeconds});\nINSERT INTO applied (script) VALUES ('0002');")),
        new(AfterScript, "INSERT INTO applied (script) VALUES ('0003');"),
    ];

    private static Task<RunOutcome> RunAsync(string database, string run, SqlScript[] scripts, Task? start = null)
    {
        var named = new NpgsqlConnectionStringBuilder(database) { ApplicationName = run }.ConnectionString;
        return Task.Run(async () =>
        {
            if (start is not null)
                await start;
            try
            {
                return new RunOutcome(DatabaseMigrationEngine.MigrateDatabase(named, scripts), null);
            }
            catch (Exception thrown)
            {
                return new RunOutcome(null, thrown);
            }
        });
    }

    private async Task<int[]> TerminateLockConnectionsAsync(string database)
    {
        var name = new NpgsqlConnectionStringBuilder(database).Database!;
        await using var server = NpgsqlDataSource.Create(ServerConnectionString);
        var pids = new List<int>();
        await using (var holders = server.CreateCommand("""
            SELECT DISTINCT l.pid FROM pg_locks l
            WHERE l.locktype = 'advisory' AND l.granted AND l.database = (SELECT oid FROM pg_database WHERE datname = $1)
              AND l.pid NOT IN (SELECT a.pid FROM pg_stat_activity a WHERE a.datname = $1 AND a.state = 'active' AND a.query LIKE '%pg_sleep(%')
            """))
        {
            holders.Parameters.AddWithValue(name);
            await using var reader = await holders.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                pids.Add(reader.GetInt32(0));
        }

        foreach (var pid in pids)
        {
            await using var terminate = server.CreateCommand("SELECT pg_terminate_backend($1)");
            terminate.Parameters.AddWithValue(pid);
            await terminate.ExecuteScalarAsync();
        }

        var waited = Stopwatch.StartNew();
        while (true)
        {
            await using var alive = server.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE pid = ANY($1)");
            alive.Parameters.AddWithValue(pids.ToArray());
            if ((long)(await alive.ExecuteScalarAsync())! == 0)
                return [.. pids];
            Assert.True(waited.Elapsed < Limit, $"the terminated lock connection(s) {string.Join(", ", pids)} were still there after {Limit}");
            await Task.Delay(50);
        }
    }

    private static async Task<string> AppliedAsync(string database)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(database) { Pooling = false }.ConnectionString);
        return (await connection.ExecuteScalarAsync<string>("SELECT coalesce(string_agg(script || ' by ' || run, ', ' ORDER BY script, run), '') FROM applied"))!;
    }

    private async Task<long> SlowStatementsRunningAsync(string database)
    {
        await using var server = NpgsqlDataSource.Create(ServerConnectionString);
        await using var command = server.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE datname = $1 AND state = 'active' AND query LIKE '%pg_sleep(%'");
        command.Parameters.AddWithValue(new NpgsqlConnectionStringBuilder(database).Database!);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed record RunOutcome(bool? Returned, Exception? Thrown)
    {
        public override string ToString()
        {
            if (Thrown is null)
                return $"returned {Returned}";
            var message = Thrown.GetBaseException().Message;
            return $"threw {Thrown.GetType().Name}: {message[..Math.Min(message.Length, 200)]}";
        }
    }
}
