using System.Diagnostics;
using Azure.Core;
using Dapper;
using DatabaseAuthentication = StarterApp.ServiceDefaults.DatabaseAuthentication;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class DatabasePoolLimitSecondAuthorTests : IClassFixture<DatabasePoolLimitSecondAuthorTests.OwnServer>, IAsyncLifetime
{
    private const int Limit = 40;
    private const int Callers = 150;
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(5);

    private readonly OwnServer _server;
    private readonly ITestOutputHelper _output;
    private readonly string _run = $"pool-limit-{Guid.NewGuid():N}";
    private readonly List<NpgsqlDataSource> _dataSources = [];
    private NpgsqlConnection _observer = null!;

    public DatabasePoolLimitSecondAuthorTests(OwnServer server, ITestOutputHelper output)
    {
        _server = server;
        _output = output;
    }

    // The observer is the superuser, so the server's reserved places keep it connected when every other place is taken.
    public async ValueTask InitializeAsync()
    {
        _observer = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_server.SuperuserConnectionString) { Pooling = false }.ConnectionString);
        await _observer.OpenAsync();
        Assert.Equal("100", await ScalarAsync<string>("SHOW max_connections"));
    }

    public async ValueTask DisposeAsync()
    {
        await using var observer = _observer;
        foreach (var dataSource in _dataSources)
            await dataSource.DisposeAsync();
        await UntilAsync(
            async () => await ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE starts_with(application_name, @name)", _run) == 0,
            "this test's sessions to close");
    }

    [Fact]
    public async Task ManyCallersAtOnce_AllGetAConnection_FromAtMostFortySessions()
    {
        var process = Process("one");

        var (burst, most) = await WatchAsync([process], BurstAsync(process));

        AssertNoneRefused(burst, most[0]);
        AssertWithinTheLimit(burst, most[0]);
    }

    [Fact]
    public async Task TwoProcessesUnderTheSameLoad_AreNeitherRefused()
    {
        var first = Process("first");
        var second = Process("second");

        var bursts = Task.WhenAll(BurstAsync(first), BurstAsync(second));
        var (seen, most) = await WatchAsync([first, second], bursts);

        AssertNoneRefused(seen[0], most[0]);
        AssertNoneRefused(seen[1], most[1]);
        AssertWithinTheLimit(seen[0], most[0]);
        AssertWithinTheLimit(seen[1], most[1]);
    }

    [Fact]
    public async Task TheConnectionsAProcessHadBeforeABurst_AreStillItsOwnAfterIt()
    {
        var process = Process("kept");
        var before = await HoldTogetherAsync(process, 5);

        var burst = await BurstAsync(process);

        var after = await SessionsAsync(process);
        var lost = before.Except(after).ToList();
        Assert.True(lost.Count == 0,
            $"{lost.Count} of the {before.Count} backends the process had before the burst were gone after it. {Describe(burst)}");
        Assert.True(burst.Backends.IsSubsetOf(after),
            $"{burst.Backends.Except(after).Count()} of the {burst.Backends.Count} backends that served the burst were gone after it. {Describe(burst)}");
    }

    [Theory]
    [InlineData("Maximum Pool Size", 3)]
    [InlineData("MaxPoolSize", Limit + 5)]
    public async Task ASizeNamedInTheConnectionString_IsHowManyItOpens_AndTheNextCallerWaitsForOne(string keyword, int size)
    {
        var process = Process("named", $"{keyword}={size}");
        using var timeout = new CancellationTokenSource(Bound);
        var held = new List<NpgsqlConnection>();
        Task<NpgsqlConnection>? next = null;
        try
        {
            for (var count = 0; count < size; count++)
                held.Add(await process.DataSource.OpenConnectionAsync(timeout.Token));
            Assert.Equal(size, (await SessionsAsync(process)).Count);

            next = process.DataSource.OpenConnectionAsync(timeout.Token).AsTask();
            var released = held[0].ProcessID;
            await held[0].DisposeAsync();
            held.RemoveAt(0);

            held.Add(await next);
            Assert.Equal(released, held[^1].ProcessID);
            Assert.Equal(size, (await SessionsAsync(process)).Count);
        }
        finally
        {
            foreach (var connection in held)
                await connection.DisposeAsync();
        }
    }

    // 100 is also the driver's own default, so naming it must not read as naming nothing.
    [Fact]
    public void TheDriversDefaultSize_WhenNamed_IsKept()
    {
        var process = Process("named-default", "Maximum Pool Size=100");

        Assert.Equal(100, PoolSizeOf(process.DataSource));
    }

    [Theory]
    [InlineData("", Limit)]
    [InlineData(";Maximum Pool Size=55", 55)]
    public async Task AProcessThatSignsInWithAToken_HasTheSameLimit(string named, int most)
    {
        var credential = DelegatedTokenCredential.Create((_, _) => new AccessToken("not-a-real-token", DateTimeOffset.UtcNow.AddHours(1)));
        await using var dataSource = DatabaseAuthentication.CreateDataSource($"Host=localhost;Database=none;Username=nobody{named}", credential);

        var size = PoolSizeOf(dataSource);
        if (named.Length > 0)
            Assert.Equal(most, size);
        else
            Assert.InRange(size, 1, most);
    }

    private static int PoolSizeOf(NpgsqlDataSource dataSource) => new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).MaxPoolSize;

    private MeasuredProcess Process(string name, string? named = null)
    {
        var applicationName = $"{_run}-{name}"[..Math.Min(63, _run.Length + name.Length + 1)];
        var settings = new NpgsqlConnectionStringBuilder(_server.OrdinaryConnectionString) { ApplicationName = applicationName };
        Assert.False(settings.ShouldSerialize("Maximum Pool Size"), "The server's connection string names a pool size, so it cannot show what happens without one.");

        var connectionString = named is null ? settings.ConnectionString : $"{settings.ConnectionString};{named}";
        var dataSource = DatabaseAuthentication.CreateDataSource(connectionString);
        _dataSources.Add(dataSource);
        return new MeasuredProcess(applicationName, dataSource);
    }

    private static async Task<Burst> BurstAsync(MeasuredProcess process)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callers = Enumerable.Range(0, Callers).Select(_ => CallAsync(process, start.Task)).ToList();
        start.SetResult();
        var answers = await Task.WhenAll(callers);

        return new Burst(
            answers.Where(answer => answer.Failure is null).Select(answer => answer.Backend).ToHashSet(),
            answers.Where(answer => answer.Failure is not null).Select(answer => answer.Failure!).ToList());
    }

    private static async Task<(int Backend, string? Failure)> CallAsync(MeasuredProcess process, Task start)
    {
        await start;
        try
        {
            await using var connection = await process.DataSource.OpenConnectionAsync();
            await using var hold = new NpgsqlCommand("SELECT pg_backend_pid() FROM pg_sleep(0.2)", connection);
            return ((int)(await hold.ExecuteScalarAsync())!, null);
        }
        catch (NpgsqlException exception)
        {
            return (0, exception is PostgresException refused ? $"{refused.SqlState} {refused.MessageText}" : exception.Message);
        }
    }

    private static async Task<List<int>> HoldTogetherAsync(MeasuredProcess process, int count)
    {
        var held = new List<NpgsqlConnection>();
        try
        {
            for (var opened = 0; opened < count; opened++)
                held.Add(await process.DataSource.OpenConnectionAsync());
            return held.Select(connection => connection.ProcessID).ToList();
        }
        finally
        {
            foreach (var connection in held)
                await connection.DisposeAsync();
        }
    }

    // The last look comes after the burst, when the pool still holds every session it opened, so a peak between two looks is not missed.
    private async Task<(T Result, int[] Most)> WatchAsync<T>(MeasuredProcess[] processes, Task<T> load)
    {
        var most = new int[processes.Length];
        bool finished;
        do
        {
            finished = load.IsCompleted;
            for (var index = 0; index < processes.Length; index++)
                most[index] = Math.Max(most[index], (await SessionsAsync(processes[index])).Count);
            if (!finished)
                await Task.WhenAny(load, Task.Delay(PollEvery));
        }
        while (!finished);

        return (await load, most);
    }

    private void AssertNoneRefused(Burst burst, int most)
    {
        _output.WriteLine($"Most sessions at once: {most}. {Describe(burst)}");
        Assert.True(burst.Failures.Count == 0, $"Most sessions at once: {most}. {Describe(burst)}");
    }

    // Every backend that served a caller counts, and more than one shows that the callers did overlap.
    private static void AssertWithinTheLimit(Burst burst, int most)
    {
        Assert.InRange(burst.Backends.Count, 2, Limit);
        Assert.InRange(most, 2, Limit);
    }

    private static string Describe(Burst burst) =>
        $"{burst.Failures.Count} of {Callers} callers failed; {burst.Backends.Count} backends served the rest."
        + string.Concat(burst.Failures.GroupBy(failure => failure).Select(group => $"\n  {group.Count()} x {group.Key}"));

    private async Task<HashSet<int>> SessionsAsync(MeasuredProcess process)
    {
        await using var command = new NpgsqlCommand("SELECT pid FROM pg_stat_activity WHERE application_name = @name", _observer);
        command.Parameters.AddWithValue("name", process.ApplicationName);
        var sessions = new HashSet<int>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            sessions.Add(reader.GetInt32(0));

        return sessions;
    }

    private async Task<T> ScalarAsync<T>(string sql, string? name = null) =>
        (await _observer.ExecuteScalarAsync<T>(sql, new { name }))!;

    private static async Task UntilAsync(Func<Task<bool>> reached, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!await reached())
        {
            Assert.True(clock.Elapsed < Bound, $"Waited {Bound.TotalSeconds:0}s for {what}.");
            await Task.Delay(PollEvery);
        }
    }

    // A server of its own: the suite's other hosts keep idle pools on theirs, and two processes at the limit need 80 of its 97 places.
    public sealed class OwnServer : IAsyncLifetime
    {
        private readonly Testcontainers.PostgreSql.PostgreSqlContainer _container = new Testcontainers.PostgreSql.PostgreSqlBuilder("postgres:16-alpine").Build();

        public string SuperuserConnectionString => _container.GetConnectionString();

        public string OrdinaryConnectionString => new NpgsqlConnectionStringBuilder(SuperuserConnectionString) { Username = "ordinary", Password = "ordinary-test-password" }.ConnectionString;

        public async ValueTask InitializeAsync()
        {
            await _container.StartAsync();
            await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(SuperuserConnectionString) { Pooling = false }.ConnectionString);
            await connection.ExecuteAsync("CREATE ROLE ordinary LOGIN PASSWORD 'ordinary-test-password' NOSUPERUSER");
        }

        public ValueTask DisposeAsync() => _container.DisposeAsync();
    }

    private sealed record MeasuredProcess(string ApplicationName, NpgsqlDataSource DataSource);

    private sealed record Burst(HashSet<int> Backends, List<string> Failures);
}
