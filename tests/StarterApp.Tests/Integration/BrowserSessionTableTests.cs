using Microsoft.Extensions.Caching.Distributed;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
public class BrowserSessionTableTests
{
    private readonly ApiTestFixture _fixture;

    public BrowserSessionTableTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task TheTable_IsUnlogged()
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = dataSource.CreateCommand("SELECT relpersistence FROM pg_class WHERE oid = to_regclass(@table)");
        command.Parameters.AddWithValue("table", $"public.{BrowserSessionStore.TableName}");

        Assert.Equal('u', await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task AnExpiredSession_IsNeverServed()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ApplicationConnectionString);
        await using var cache = BrowserSessionStore.CreatePostgresCache(dataSource, clock);
        var store = new BrowserSessionStore(cache);
        var cookie = BrowserSessionStore.NewSecret();

        await store.SaveSessionAsync(cookie, new BrowserSessionRecord { CsrfToken = "csrf" }, TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.NotNull(await store.GetSessionAsync(cookie, CancellationToken.None));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(await store.GetSessionAsync(cookie, CancellationToken.None));
    }

    [Fact]
    public async Task AnExpiredRow_IsDeleted_OnceTheCleanupIntervalHasPassed()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ApplicationConnectionString);
        await using var cache = BrowserSessionStore.CreatePostgresCache(dataSource, clock);
        var key = $"made-up-expired-{Guid.NewGuid():N}";

        await cache.SetAsync(key, [1], new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1) });
        await WaitForAsync(async () => await RowCountAsync(key) == 1);

        clock.Advance(TimeSpan.FromMinutes(31));
        await cache.GetAsync("made-up-other");

        Assert.True(await WaitForAsync(async () => await RowCountAsync(key) == 0), "The expired row was still in the table 10 seconds after the cleanup was due.");
    }

    [Fact]
    public async Task TheWorkersLogin_CannotReadTheTable()
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.WorkerConnectionString);
        await using var command = dataSource.CreateCommand($"SELECT count(*) FROM public.{BrowserSessionStore.TableName}");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task TheApisLogin_CannotCreateATable()
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ApplicationConnectionString);
        await using var command = dataSource.CreateCommand("CREATE TABLE public.made_up_session_store (id int NOT NULL)");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    private async Task<long> RowCountAsync(string key)
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = dataSource.CreateCommand($"SELECT count(*) FROM public.{BrowserSessionStore.TableName} WHERE id = @id");
        command.Parameters.AddWithValue("id", key);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<bool> WaitForAsync(Func<Task<bool>> condition)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await condition())
                return true;
            await Task.Delay(100);
        }

        return false;
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualClock(DateTimeOffset now)
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
