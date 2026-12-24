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

        // The first read of the session cache starts its cleanup in the background; it must be over before the tables are locked.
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
            busy++;
            if (reader.GetString(1) == "Lock")
                waitingQueries.Add(Regex.Replace(reader.GetString(2), @"\s+", " ").Trim());
        }

        return new Observation(waitingQueries.Count, busy, waitingQueries);
    }

    private sealed record Observation(int Waiting, int Busy, IReadOnlyList<string> WaitingQueries);
}
