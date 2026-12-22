using System.Collections.Concurrent;
using System.Globalization;
using Serilog.Core;

namespace StarterApp.Tests.Integration;

internal static class MigratorTestSupport
{
    public static string ScratchDatabase(ApiTestFixture fixture) =>
        new NpgsqlConnectionStringBuilder(fixture.MigratorConnectionString) { Database = "migration_" + Guid.NewGuid().ToString("N")[..12] }.ConnectionString;

    public static async Task<string[]> JournalAsync(string database)
    {
        await using var dataSource = NpgsqlDataSource.Create(database);
        await using var command = dataSource.CreateCommand("SELECT scriptname FROM public.schemaversions ORDER BY scriptname");
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync())
            names.Add(reader.GetString(0));
        return [.. names];
    }

    public static async Task<T> ScalarAsync<T>(string database, string sql)
    {
        await using var dataSource = NpgsqlDataSource.Create(database);
        await using var command = dataSource.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    public static async Task ExecuteAsync(string database, string sql)
    {
        await using var dataSource = NpgsqlDataSource.Create(database);
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    public static MigrationSessionOptions Options(params (string Key, string Value)[] settings) =>
        MigrationSessionOptions.From(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(setting => setting.Key, setting => (string?)setting.Value))
            .Build());
}

internal sealed class MigratorLogCapture : IDisposable
{
    private readonly ConcurrentQueue<LogEvent> _events = new();
    private readonly ILogger _previous;
    private readonly Logger _logger;

    public MigratorLogCapture()
    {
        _previous = Log.Logger;
        _logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(new Sink(_events)).CreateLogger();
        Log.Logger = _logger;
    }

    public string Text => string.Join("\n", _events.Select(logEvent =>
        logEvent.RenderMessage(CultureInfo.InvariantCulture) + (logEvent.Exception is null ? "" : "\n" + logEvent.Exception)));

    public void Dispose()
    {
        Log.Logger = _previous;
        _logger.Dispose();
    }

    private sealed class Sink(ConcurrentQueue<LogEvent> events) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => events.Enqueue(logEvent);
    }
}
