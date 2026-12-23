using Dapper;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class TestDatabaseResetTests
{
    private readonly ApiTestFixture _fixture;

    public TestDatabaseResetTests(ApiTestFixture fixture) => _fixture = fixture;

    // A second session stands in for a write that lands after a test's last response: it holds one of the tables the reset
    // truncates, then asks for one the reset already holds, so each waits on the other and PostgreSQL ends the reset.
    [Fact]
    public async Task AResetThatLosesADeadlockToALateWrite_ResetsAgain_AndCompletes()
    {
        await _fixture.ResetDatabaseAsync();
        await using var late = new NpgsqlConnection(_fixture.ConnectionString);
        await late.OpenAsync();
        var latePid = await late.ExecuteScalarAsync<int>("SELECT pg_backend_pid()");
        var tables = (await late.QueryAsync<string>(
            """
            SELECT format('%I.%I', schemaname, tablename) FROM pg_tables
            WHERE schemaname NOT IN ('pg_catalog', 'information_schema') AND tablename <> 'schemaversions'
            ORDER BY 1 DESC
            """)).ToList();

        var lateWritesEnded = 0;
        // The reset locks its tables in an order of its own, so each is tried until it is one the reset reaches after another.
        foreach (var table in tables)
        {
            await using var lateWrite = await late.BeginTransactionAsync();
            await late.ExecuteAsync($"LOCK TABLE {table} IN ROW EXCLUSIVE MODE", transaction: lateWrite);
            var reset = _fixture.ResetDatabaseAsync();
            var heldByTheReset = await TableTheResetHoldsWhileItWaitsAsync(latePid);
            if (heldByTheReset is null)
            {
                await lateWrite.CommitAsync();
                await reset;
                continue;
            }

            var lateWriteWasEnded = false;
            try
            {
                await late.ExecuteAsync($"LOCK TABLE {heldByTheReset} IN ROW EXCLUSIVE MODE", transaction: lateWrite);
                await lateWrite.CommitAsync();
            }
            catch (PostgresException deadlock) when (deadlock.SqlState == PostgresErrorCodes.DeadlockDetected)
            {
                lateWriteWasEnded = true;
            }

            await reset;
            // PostgreSQL ends whichever session checks first once the two wait on each other: the reset, unless its one check came before the late write asked.
            if (!lateWriteWasEnded)
                return;
            lateWritesEnded++;
        }

        Assert.Fail(lateWritesEnded > 0
            ? $"PostgreSQL ended the late write, not the reset, on each of the {lateWritesEnded} tables tried, so no run made the reset lose."
            : "No table was found that the reset waits on while it holds another, so the deadlock could not be set up.");
    }

    private async Task<string?> TableTheResetHoldsWhileItWaitsAsync(int latePid)
    {
        await using var watch = new NpgsqlConnection(_fixture.ConnectionString);
        await watch.OpenAsync();
        const string waiting = "SELECT pid FROM pg_locks WHERE NOT granted AND mode = 'AccessExclusiveLock' AND locktype = 'relation' AND pid <> @latePid LIMIT 1";
        const string held = "SELECT relation::regclass::text FROM pg_locks WHERE pid = @pid AND granted AND mode = 'AccessExclusiveLock' AND locktype = 'relation' LIMIT 1";
        for (var tries = 0; tries < 60; tries++)
        {
            if (await watch.ExecuteScalarAsync<int?>(waiting, new { latePid }) is { } pid)
                return await watch.ExecuteScalarAsync<string?>(held, new { pid });
            await Task.Delay(50);
        }

        return null;
    }
}
