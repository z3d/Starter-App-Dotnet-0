using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class ReadinessOnePooledConnectionTests : IAsyncLifetime
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Watch = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(20);

    private readonly ApiTestFixture _fixture;
    private readonly ITestOutputHelper _output;
    private readonly string _applicationName = $"readiness-probe-{Guid.NewGuid():N}";
    private WebApplicationFactory<IApiMarker>? _factory;

    public ReadinessOnePooledConnectionTests(ApiTestFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
            await _factory.DisposeAsync();
    }

    [Fact]
    public async Task AReadinessRequest_HoldsOnePooledConnectionAtATime_WhileItsDatabaseChecksWait()
    {
        using var timeout = new CancellationTokenSource(Bound * 3);
        var cancellation = timeout.Token;
        var client = HostNamedInPgStatActivity();

        // The first readiness request makes the host's connections; the session cache's own cleanup, which it starts unawaited, is not counted.
        using (var warmUp = await client.GetAsync("/health/readiness", cancellation))
            Assert.Equal(HttpStatusCode.OK, warmUp.StatusCode);

        await using var observer = new NpgsqlConnection(_fixture.ConnectionString);
        await observer.OpenAsync(cancellation);
        await UntilAsync(observer, seen => seen.Busy == 0, "the test host's connections to go idle after the first readiness request", cancellation);

        var mostWaiting = 0;
        var mostBusy = 0;
        var waitingQueries = new HashSet<string>(StringComparer.Ordinal);
        var released = false;
        HttpResponseMessage response;
        string body;

        await using var locker = new NpgsqlConnection(_fixture.ConnectionString);
        await locker.OpenAsync(cancellation);
        await using var locks = await locker.BeginTransactionAsync(cancellation);
        try
        {
            await using (var lockTables = new NpgsqlCommand(
                $"LOCK TABLE public.schemaversions, public.{BrowserSessionStore.TableName} IN ACCESS EXCLUSIVE MODE", locker, locks))
                await lockTables.ExecuteNonQueryAsync(cancellation);

            var request = client.GetAsync("/health/readiness", cancellation);
            await UntilAsync(observer, seen => seen.Waiting > 0, "a readiness check to wait on a locked table", cancellation);

            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < Watch)
            {
                var seen = await ObserveAsync(observer, cancellation);
                mostWaiting = Math.Max(mostWaiting, seen.Waiting);
                mostBusy = Math.Max(mostBusy, seen.Busy);
                waitingQueries.UnionWith(seen.WaitingQueries);
                await Task.Delay(PollEvery, cancellation);
            }

            Assert.False(request.IsCompleted, "The readiness request was answered while the tables its checks read were locked.");

            await locks.RollbackAsync(CancellationToken.None);
            released = true;

            response = await request.WaitAsync(Bound, cancellation);
            body = await response.Content.ReadAsStringAsync(cancellation);
        }
        finally
        {
            if (!released)
                await locks.RollbackAsync(CancellationToken.None);
        }

        using (response)
        {
            _output.WriteLine($"Most connections waiting on a lock at once: {mostWaiting}. Most connections not idle at once: {mostBusy}.");
            foreach (var query in waitingQueries.Order(StringComparer.Ordinal))
                _output.WriteLine($"Waited: {query}");

            Assert.True(response.StatusCode == HttpStatusCode.OK, $"Readiness answered {(int)response.StatusCode} once the locks were gone: {body}");
            using var report = JsonDocument.Parse(body);
            Assert.Equal("Healthy", report.RootElement.GetProperty("status").GetString());

            Assert.True(mostWaiting == 1,
                $"One readiness request had {mostWaiting} pooled connections waiting at once, so its database checks ran together. Each waited on:\n  "
                + string.Join("\n  ", waitingQueries.Order(StringComparer.Ordinal)));
        }
    }

    [Fact]
    public async Task TheSessionCachesOwnCleanup_WaitingBesideAReadinessCheck_IsNotCountedAsTheRequests()
    {
        using var timeout = new CancellationTokenSource(Bound * 3);
        var cancellation = timeout.Token;
        var client = HostNamedInPgStatActivity();
        var expired = $"expired-{Guid.NewGuid():N}";

        await using var observer = new NpgsqlConnection(_fixture.ConnectionString);
        await observer.OpenAsync(cancellation);
        await using var locker = new NpgsqlConnection(_fixture.ConnectionString);
        await locker.OpenAsync(cancellation);
        await using (var plant = new NpgsqlCommand(
            $"INSERT INTO public.{BrowserSessionStore.TableName} (id, value, expiresattime) VALUES (@id, '\\x00', now() - interval '1 minute')", locker))
        {
            plant.Parameters.AddWithValue("id", expired);
            await plant.ExecuteNonQueryAsync(cancellation);
        }

        await using var locks = await locker.BeginTransactionAsync(cancellation);
        var released = false;
        try
        {
            await using (var holdTheRow = new NpgsqlCommand($"SELECT 1 FROM public.{BrowserSessionStore.TableName} WHERE id = @id FOR UPDATE", locker, locks))
            {
                holdTheRow.Parameters.AddWithValue("id", expired);
                await holdTheRow.ExecuteScalarAsync(cancellation);
            }

            // The first read of the session cache on this host starts the cleanup, which then waits on the held row.
            using (var first = await client.GetAsync("/health/readiness", cancellation))
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var clock = Stopwatch.StartNew();
            while (!await CleanupIsWaitingAsync(observer, cancellation))
            {
                Assert.True(clock.Elapsed < Bound,
                    $"Waited {Bound.TotalSeconds:0}s for the session cache's cleanup to wait on the held row. Waiting on a lock now:\n  "
                    + string.Join("\n  ", await WaitingOnALockAsync(observer, cancellation)));
                await Task.Delay(PollEvery, cancellation);
            }

            await using (var lockTable = new NpgsqlCommand("LOCK TABLE public.schemaversions IN ACCESS EXCLUSIVE MODE", locker, locks))
                await lockTable.ExecuteNonQueryAsync(cancellation);

            var request = client.GetAsync("/health/readiness", cancellation);
            await UntilAsync(observer, seen => seen.Waiting > 0, "a readiness check to wait on the locked table", cancellation);
            var mostWaiting = 0;
            var cleanupStillWaiting = true;
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < Watch)
            {
                mostWaiting = Math.Max(mostWaiting, (await ObserveAsync(observer, cancellation)).Waiting);
                cleanupStillWaiting &= await CleanupIsWaitingAsync(observer, cancellation);
                await Task.Delay(PollEvery, cancellation);
            }

            await locks.RollbackAsync(CancellationToken.None);
            released = true;
            using var response = await request.WaitAsync(Bound, cancellation);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(cleanupStillWaiting, "The session cache's cleanup stopped waiting during the watch, so the watch did not have it beside the readiness check.");
            Assert.Equal(1, mostWaiting);
        }
        finally
        {
            if (!released)
                await locks.RollbackAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData("DELETE FROM public.browser_sessions WHERE expiresAtTime < $1", true)]
    [InlineData("DELETE  FROM public.browser_sessions\n WHERE expiresAtTime < $1 ", true)]
    [InlineData("DELETE FROM public.browser_sessions WHERE expiresattime < $1", false)]
    [InlineData("DELETE FROM public.browser_sessions WHERE expiresAtTime < $1; SELECT 1", false)]
    [InlineData("DELETE FROM public.browser_sessions WHERE id = $1", false)]
    [InlineData("DELETE FROM public.browser_sessions", false)]
    [InlineData("DELETE FROM public.other_sessions WHERE expiresAtTime < $1", false)]
    [InlineData("SELECT count(*) FROM public.browser_sessions WHERE expiresattime < $1", false)]
    [InlineData("SELECT scriptname FROM schemaversions", false)]
    public void OnlyTheSessionCachesOwnCleanupStatement_IsToldApart(string query, bool isTheCleanup)
    {
        Assert.Equal(isTheCleanup, IsTheSessionCachesOwnCleanup(query));
    }

    // Exactly the statement Microsoft.Extensions.Caching.Postgres sends from PostgresCache.ScanForExpiredItemsIfRequired, as Npgsql rewrites it.
    internal static bool IsTheSessionCachesOwnCleanup(string query) =>
        Regex.Replace(query, @"\s+", " ").Trim() == $"DELETE FROM public.{BrowserSessionStore.TableName} WHERE expiresAtTime < $1";

    private async Task<bool> CleanupIsWaitingAsync(NpgsqlConnection observer, CancellationToken cancellation) =>
        (await WaitingOnALockAsync(observer, cancellation)).Any(IsTheSessionCachesOwnCleanup);

    private async Task<List<string>> WaitingOnALockAsync(NpgsqlConnection observer, CancellationToken cancellation)
    {
        await using var command = new NpgsqlCommand(
            "SELECT query FROM pg_stat_activity WHERE application_name = @name AND wait_event_type = 'Lock'", observer);
        command.Parameters.AddWithValue("name", _applicationName);
        var queries = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        while (await reader.ReadAsync(cancellation))
            queries.Add(reader.GetString(0));

        return queries;
    }

    private HttpClient HostNamedInPgStatActivity()
    {
        var connectionString = new NpgsqlConnectionStringBuilder(_fixture.ApplicationConnectionString) { ApplicationName = _applicationName }.ConnectionString;
        _factory = _fixture.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:database", connectionString));

        var dataSource = _factory.Services.GetRequiredService<NpgsqlDataSource>();
        Assert.Equal(_applicationName, new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).ApplicationName);

        return _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private async Task UntilAsync(NpgsqlConnection observer, Func<Observation, bool> reached, string what, CancellationToken cancellation)
    {
        var clock = Stopwatch.StartNew();
        while (!reached(await ObserveAsync(observer, cancellation)))
        {
            Assert.True(clock.Elapsed < Bound, $"Waited {Bound.TotalSeconds:0}s for {what}.");
            await Task.Delay(PollEvery, cancellation);
        }
    }

    private async Task<Observation> ObserveAsync(NpgsqlConnection observer, CancellationToken cancellation)
    {
        await using var command = new NpgsqlCommand(
            "SELECT state, coalesce(wait_event_type, ''), query FROM pg_stat_activity WHERE application_name = @name AND state <> 'idle'", observer);
        command.Parameters.AddWithValue("name", _applicationName);

        var busy = 0;
        var waitingQueries = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellation);
        while (await reader.ReadAsync(cancellation))
        {
            if (IsTheSessionCachesOwnCleanup(reader.GetString(2)))
                continue;
            busy++;
            if (reader.GetString(1) == "Lock")
                waitingQueries.Add(Regex.Replace(reader.GetString(2), @"\s+", " ").Trim());
        }

        return new Observation(waitingQueries.Count, busy, waitingQueries);
    }

    private sealed record Observation(int Waiting, int Busy, IReadOnlyList<string> WaitingQueries);
}
