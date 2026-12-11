using Microsoft.Extensions.Logging;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class JobRunRecorderTests : IAsyncLifetime
{
    private readonly ApiTestFixture _fixture;

    public JobRunRecorderTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async ValueTask InitializeAsync() => await _fixture.ResetDatabaseAsync();

    public async ValueTask DisposeAsync() => await Task.CompletedTask;

    private NpgsqlJobRunRecorder CreateRecorder(int retentionDays = 30) =>
        new(NpgsqlDataSource.Create(_fixture.WorkerConnectionString), retentionDays, new LoggerFactory().CreateLogger<NpgsqlJobRunRecorder>(), TimeProvider.System);

    [Fact]
    public async Task StartAndComplete_PersistsTheFullRunRecord()
    {
        var recorder = CreateRecorder();
        var startedOnUtc = DateTimeOffset.UtcNow;

        var runId = await recorder.StartRunAsync("test-job", startedOnUtc, CancellationToken.None);
        Assert.NotEqual(Guid.Empty, runId);

        await recorder.CompleteRunAsync(runId, startedOnUtc.AddSeconds(5), "Succeeded", "{\"deleted\":3}", CancellationToken.None);

        var row = await LoadRunAsync(runId);
        Assert.Equal("test-job", row.JobName);
        Assert.Equal("Succeeded", row.Outcome);
        Assert.Equal("{\"deleted\":3}", row.Summary);
        Assert.NotNull(row.CompletedOnUtc);
    }

    [Fact]
    public async Task RecordRun_PersistsASingleShotAggregateRow()
    {
        var recorder = CreateRecorder();
        var startedOnUtc = DateTimeOffset.UtcNow.AddMinutes(-15);

        await recorder.RecordRunAsync("outbox-processor", startedOnUtc, DateTimeOffset.UtcNow, "Degraded",
            "{\"published\":10,\"errored\":1,\"retried\":2,\"purged\":0}", CancellationToken.None);

        var (count, outcome) = await CountRunsAsync("outbox-processor");
        Assert.Equal(1, count);
        Assert.Equal("Degraded", outcome);
    }

    [Fact]
    public async Task RecorderFailure_IsSwallowed_AndNeverThrows()
    {
        var broken = new NpgsqlJobRunRecorder(
            NpgsqlDataSource.Create("Host=localhost;Port=1;Database=nope;Username=x;Password=y;Timeout=1"),
            30,
            new LoggerFactory().CreateLogger<NpgsqlJobRunRecorder>(), TimeProvider.System);

        var runId = await broken.StartRunAsync("test-job", DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(Guid.Empty, runId);
        await broken.CompleteRunAsync(runId, DateTimeOffset.UtcNow, "Succeeded", "{}", CancellationToken.None);
        await broken.RecordRunAsync("test-job", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "Succeeded", "{}", CancellationToken.None);
    }

    [Fact]
    public async Task RetentionPurge_DeletesRowsOlderThanRetention()
    {
        var recorder = CreateRecorder(retentionDays: 7);

        // An old row well past retention, inserted directly.
        await using (var connection = new NpgsqlConnection(_fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "INSERT INTO job_runs (id, job_name, started_on_utc, completed_on_utc, outcome, summary) " +
                "VALUES (@id, 'old-job', now() - interval '30 days', now() - interval '30 days', 'Succeeded', '{}')", connection);
            command.Parameters.AddWithValue("id", Guid.CreateVersion7());
            await command.ExecuteNonQueryAsync();
        }

        // Any recording call triggers the opportunistic purge (first call in this process window).
        await recorder.RecordRunAsync("fresh-job", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "Succeeded", "{}", CancellationToken.None);

        var (oldCount, _) = await CountRunsAsync("old-job");
        var (freshCount, _) = await CountRunsAsync("fresh-job");
        Assert.Equal(0, oldCount);
        Assert.Equal(1, freshCount);
    }

    [Fact]
    public async Task TheJobWatch_ReadsEachJobsLatestStart_AndTheOutcomeOfItsLatestFinishedRun()
    {
        var recorder = CreateRecorder();
        var now = DateTimeOffset.UtcNow;
        var at = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)).AddHours(-1);
        await recorder.RecordRunAsync("payload-archive-cleanup", at, at.AddSeconds(2), "Succeeded", "{}", CancellationToken.None);
        await recorder.RecordRunAsync("payload-archive-cleanup", at.AddMinutes(5), at.AddMinutes(5).AddSeconds(50), "Failed", "{}", CancellationToken.None);
        await recorder.StartRunAsync("payload-archive-cleanup", at.AddMinutes(10), CancellationToken.None);
        await recorder.RecordRunAsync("nightly-report", at, at.AddMinutes(1), "Degraded", "{}", CancellationToken.None);
        await recorder.RecordRunAsync("outbox-processor", at, at, "Succeeded", "{}", CancellationToken.None);
        var history = new NpgsqlJobRunHistory(NpgsqlDataSource.Create(_fixture.WorkerConnectionString));

        var runs = await history.LastRunsAsync(["payload-archive-cleanup", "nightly-report", "never-run"], CancellationToken.None);

        Assert.NotNull(runs);
        Assert.Equal(["nightly-report", "payload-archive-cleanup"], runs.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new LastRun(at.AddMinutes(10), "Failed", at.AddMinutes(10)), runs["payload-archive-cleanup"]);
        Assert.Equal(new LastRun(at, "Degraded"), runs["nightly-report"]);
    }

    [Fact]
    public async Task TheJobWatch_ReadsTheFirstRunLeftUnfinishedSinceAJobLastFinished()
    {
        var recorder = CreateRecorder();
        var now = DateTimeOffset.UtcNow;
        var at = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)).AddHours(-6);
        await recorder.StartRunAsync("killed-then-fine", at, CancellationToken.None);
        await recorder.RecordRunAsync("killed-then-fine", at.AddHours(1), at.AddHours(1).AddSeconds(2), "Succeeded", "{}", CancellationToken.None);
        await recorder.RecordRunAsync("fine-then-killed", at, at.AddSeconds(2), "Succeeded", "{}", CancellationToken.None);
        await recorder.StartRunAsync("fine-then-killed", at.AddHours(1), CancellationToken.None);
        await recorder.StartRunAsync("fine-then-killed", at.AddHours(2), CancellationToken.None);
        await recorder.StartRunAsync("always-killed", at.AddHours(1), CancellationToken.None);
        await recorder.StartRunAsync("always-killed", at.AddHours(2), CancellationToken.None);
        var history = new NpgsqlJobRunHistory(NpgsqlDataSource.Create(_fixture.WorkerConnectionString));

        var runs = await history.LastRunsAsync(["killed-then-fine", "fine-then-killed", "always-killed"], CancellationToken.None);

        Assert.NotNull(runs);
        Assert.Equal(new LastRun(at.AddHours(1), "Succeeded"), runs["killed-then-fine"]);
        Assert.Equal(new LastRun(at.AddHours(2), "Succeeded", at.AddHours(1)), runs["fine-then-killed"]);
        Assert.Equal(new LastRun(at.AddHours(2), null, at.AddHours(1)), runs["always-killed"]);
    }

    [Fact]
    public async Task TheJobWatch_RemembersWhenItFirstWatchedAJob_AcrossWorkers()
    {
        var now = DateTimeOffset.UtcNow;
        var first = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)).AddHours(-3);

        var seen = await new NpgsqlJobRunHistory(NpgsqlDataSource.Create(_fixture.WorkerConnectionString)).WatchedSinceAsync(["nightly-report"], first, CancellationToken.None);
        var afterARestart = await new NpgsqlJobRunHistory(NpgsqlDataSource.Create(_fixture.WorkerConnectionString)).WatchedSinceAsync(["nightly-report", "added-later"], first.AddHours(2), CancellationToken.None);

        Assert.Equal(first, seen["nightly-report"]);
        Assert.Equal(first, afterARestart["nightly-report"]);
        Assert.Equal(first.AddHours(2), afterARestart["added-later"]);
    }

    private async Task<(string JobName, string? Outcome, string? Summary, DateTimeOffset? CompletedOnUtc)> LoadRunAsync(Guid runId)
    {
        await using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT job_name, outcome, summary, completed_on_utc FROM job_runs WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", runId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync(), $"job_runs row {runId} not found");
        return (
            reader.GetString(0),
            await reader.IsDBNullAsync(1) ? null : reader.GetString(1),
            await reader.IsDBNullAsync(2) ? null : reader.GetString(2),
            await reader.IsDBNullAsync(3) ? null : await reader.GetFieldValueAsync<DateTimeOffset>(3));
    }

    private async Task<(long Count, string? Outcome)> CountRunsAsync(string jobName)
    {
        await using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*), max(outcome) FROM job_runs WHERE job_name = @jobName", connection);
        command.Parameters.AddWithValue("jobName", jobName);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetInt64(0), await reader.IsDBNullAsync(1) ? null : reader.GetString(1));
    }
}
