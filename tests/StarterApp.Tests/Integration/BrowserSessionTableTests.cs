using System.Globalization;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using StarterApp.Application.Infrastructure.HealthChecks;
using StarterApp.Application.Infrastructure.Identity.Session;
using StarterApp.Tests.Infrastructure.Identity;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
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
        using var keyRing = new TestKeyRing();
        var store = keyRing.Store(cache);
        var cookie = BrowserSessionStore.NewSecret();

        await store.SaveSessionAsync(cookie, new BrowserSessionRecord { CsrfToken = "csrf" }, TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.NotNull(await store.GetSessionAsync(cookie, CancellationToken.None));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(await store.GetSessionAsync(cookie, CancellationToken.None));
    }

    [Theory]
    [InlineData("2026-04-04T15:00:00Z")]
    [InlineData("2026-04-04T16:00:00Z")]
    [InlineData("2026-10-03T15:30:00Z")]
    [InlineData("2026-07-01T00:00:00Z")]
    public async Task OnAConnectionNotInUtc_ASessionExpiresWhenItShould(string savedAt)
    {
        var clock = new ManualClock(DateTimeOffset.Parse(savedAt, CultureInfo.InvariantCulture));
        var connectionString = new NpgsqlConnectionStringBuilder(_fixture.ApplicationConnectionString) { Timezone = "Australia/Sydney" }.ConnectionString;
        await using var dataSource = StarterApp.ServiceDefaults.DatabaseAuthentication.CreateDataSource(connectionString);
        await using var cache = BrowserSessionStore.CreatePostgresCache(dataSource, clock);
        using var keyRing = new TestKeyRing();
        var store = keyRing.Store(cache);
        var cookie = BrowserSessionStore.NewSecret();
        var lifetime = TimeSpan.FromMinutes(30);

        await store.SaveSessionAsync(cookie, new BrowserSessionRecord { CsrfToken = "csrf" }, lifetime, CancellationToken.None);

        clock.Advance(lifetime - TimeSpan.FromSeconds(1));
        Assert.NotNull(await store.GetSessionAsync(cookie, CancellationToken.None));
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(await store.GetSessionAsync(cookie, CancellationToken.None));
        await store.RemoveSessionAsync(cookie, CancellationToken.None);
    }

    [Fact]
    public async Task AFailingCleanup_DegradesTheHealthCheck()
    {
        var key = await InsertRowExpiredTwoHoursAgoAsync();
        var role = $"made_up_no_delete_{Guid.NewGuid():N}";
        await AsAdministratorAsync($"CREATE ROLE {role} LOGIN PASSWORD 'made-up'; GRANT USAGE ON SCHEMA public TO {role}; GRANT SELECT, INSERT, UPDATE ON public.{BrowserSessionStore.TableName} TO {role}");
        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString) { Username = role, Password = "made-up" }.ConnectionString;
            await using var dataSource = NpgsqlDataSource.Create(connectionString);
            await using var cache = BrowserSessionStore.CreatePostgresCache(dataSource, TimeProvider.System);
            var check = new BrowserSessionCleanupHealthCheck(cache, dataSource, TimeProvider.System);

            await check.CheckHealthAsync(new HealthCheckContext());
            await Task.Delay(TimeSpan.FromSeconds(2));
            var result = await check.CheckHealthAsync(new HealthCheckContext());

            Assert.Equal(HealthStatus.Degraded, result.Status);
            Assert.Contains("the cleanup of expired sessions is failing", result.Description, StringComparison.Ordinal);
            Assert.Equal(1, await RowCountAsync(key));
        }
        finally
        {
            await AsAdministratorAsync($"DELETE FROM public.{BrowserSessionStore.TableName} WHERE id = '{key}'; DROP OWNED BY {role}; DROP ROLE {role}");
        }
    }

    [Fact]
    public async Task AWorkingCleanup_LeavesTheHealthCheckHealthy()
    {
        var key = await InsertRowExpiredTwoHoursAgoAsync();
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ApplicationConnectionString);
        await using var cache = BrowserSessionStore.CreatePostgresCache(dataSource, TimeProvider.System);
        var check = new BrowserSessionCleanupHealthCheck(cache, dataSource, TimeProvider.System);

        Assert.True(await WaitForAsync(async () => (await check.CheckHealthAsync(new HealthCheckContext())).Status == HealthStatus.Healthy),
            "The health check did not report healthy 10 seconds after a working cleanup was due.");
        Assert.Equal(0, await RowCountAsync(key));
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

    private async Task<string> InsertRowExpiredTwoHoursAgoAsync()
    {
        var key = $"made-up-overdue-{Guid.NewGuid():N}";
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = dataSource.CreateCommand(
            $"INSERT INTO public.{BrowserSessionStore.TableName} (id, value, expiresattime, absoluteexpiration) VALUES (@id, '\\x01', now() - interval '2 hours', now() - interval '2 hours')");
        command.Parameters.AddWithValue("id", key);
        await command.ExecuteNonQueryAsync();
        return key;
    }

    private async Task AsAdministratorAsync(string sql)
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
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
