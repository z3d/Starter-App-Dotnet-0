using Dapper;
using Microsoft.AspNetCore.TestHost;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class DeadlockRetryTests : IAsyncLifetime
{
    private const string Tenant = "deadlock-tenant";
    private static readonly TimeSpan Hung = TimeSpan.FromSeconds(60);

    private readonly ApiTestFixture _fixture;

    public DeadlockRetryTests(ApiTestFixture fixture) => _fixture = fixture;

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task ARealDeadlock_IsRetriedByTheApiContextsStrategy_AndOnlyTheRetriedAttemptsWritesAreKept()
    {
        var (first, second) = await SeedTwoProductsAsync();

        await using var scope = _fixture.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var strategy = context.Database.CreateExecutionStrategy();

        var firstRowLocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRowLockedByOther = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        Exception? firstAttemptFailure = null;

        var other = Task.Run(async () =>
        {
            await firstRowLocked.Task.WaitAsync(Hung);
            await using var connection = new NpgsqlConnection(_fixture.ConnectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await ExecuteAsync(connection, transaction, "SET LOCAL deadlock_timeout = '30s'");
            await ExecuteAsync(connection, transaction, $"UPDATE products SET description = 'other' WHERE id = {second}");
            secondRowLockedByOther.SetResult();
            await ExecuteAsync(connection, transaction, $"UPDATE products SET description = 'other' WHERE id = {first}");
            await transaction.CommitAsync();
        });

        await strategy.ExecuteAsync(async () =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            context.ChangeTracker.Clear();
            await using var transaction = await context.Database.BeginTransactionAsync();
            try
            {
                await context.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', {0}, true)", Tenant);
                await context.Database.ExecuteSqlRawAsync("UPDATE products SET name = {0} WHERE id = {1}", $"attempt-{attempt}", first);
                if (attempt == 1)
                {
                    firstRowLocked.SetResult();
                    await secondRowLockedByOther.Task.WaitAsync(Hung);
                }
                await context.Database.ExecuteSqlRawAsync("UPDATE products SET name = {0} WHERE id = {1}", $"attempt-{attempt}", second);
                await transaction.CommitAsync();
            }
            catch (Exception exception) when (attempt == 1)
            {
                firstAttemptFailure = exception;
                throw;
            }
        });

        await other.WaitAsync(Hung);

        Assert.Equal(2, attempts);
        Assert.Equal(PostgresErrorCodes.DeadlockDetected, FindPostgres(firstAttemptFailure)?.SqlState);
        var names = await ReadNamesAsync(first, second);
        Assert.Equal(["attempt-2", "attempt-2"], names);
    }

    [Fact]
    public async Task EveryDbContextTheApiRegisters_RetriesADeadlock_ExactlyOnceMore()
    {
        var contextTypes = new List<Type>();
        await using var factory = _fixture.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            contextTypes.AddRange(services
                .Select(descriptor => descriptor.ServiceType)
                .Where(type => type.IsClass && typeof(DbContext).IsAssignableFrom(type))
                .Distinct())));
        _ = factory.Services;

        Assert.NotEmpty(contextTypes);
        Assert.Contains(typeof(ApplicationDbContext), contextTypes);

        foreach (var contextType in contextTypes)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
            var calls = 0;

            await context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    throw new PostgresException("deadlock detected", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected);
                return Task.CompletedTask;
            });

            Assert.True(calls == 2, $"{contextType.Name}'s execution strategy ran the unit of work {calls} time(s) for a deadlock; expected 2.");
        }
    }

    private async Task<(int First, int Second)> SeedTwoProductsAsync()
    {
        await using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"INSERT INTO products (name, price_amount, stock, tenant_id, owner_subject) VALUES ('seed-a', 1, 1, '{Tenant}', 'deadlock-owner'), ('seed-b', 1, 1, '{Tenant}', 'deadlock-owner') RETURNING id",
            connection);
        var ids = new List<int>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                ids.Add(reader.GetInt32(0));
        }
        ids.Sort();
        return (ids[0], ids[1]);
    }

    private async Task<string[]> ReadNamesAsync(int first, int second)
    {
        await using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        return [.. await connection.QueryAsync<string>("SELECT name FROM products WHERE id IN (@first, @second) ORDER BY id", new { first, second })];
    }

    private static Task<int> ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql) =>
        connection.ExecuteAsync(sql, transaction: transaction);

    private static PostgresException? FindPostgres(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
                return postgres;
        }
        return null;
    }
}
