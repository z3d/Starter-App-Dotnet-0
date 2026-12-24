using System.Collections.Concurrent;
using System.Globalization;
using Serilog.Core;

namespace StarterApp.Tests.Integration;

internal sealed class ScratchDatabases(ApiTestFixture fixture) : IAsyncDisposable
{
    public const string Prefix = "migration_";

    private readonly ConcurrentBag<string> _names = [];

    public string Create()
    {
        var name = Prefix + Guid.NewGuid().ToString("N")[..12];
        _names.Add(name);
        return new NpgsqlConnectionStringBuilder(fixture.MigratorConnectionString) { Database = name }.ConnectionString;
    }

    // FORCE ends the sessions still connected to the database, which a plain DROP DATABASE would refuse to drop under.
    public async ValueTask DisposeAsync()
    {
        await using var server = NpgsqlDataSource.Create(fixture.ConnectionString);
        var failures = new List<Exception>();
        foreach (var name in _names)
        {
            try
            {
                await using var drop = server.CreateCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)");
                await drop.ExecuteNonQueryAsync();
            }
            catch (NpgsqlException notDropped)
            {
                failures.Add(notDropped);
            }
        }

        if (failures.Count > 0)
            throw new AggregateException("A scratch database could not be dropped.", failures);
    }

    public static async Task<IReadOnlyList<string>> LeftBehindAsync(string serverConnectionString)
    {
        await using var server = NpgsqlDataSource.Create(serverConnectionString);
        await using var command = server.CreateCommand("SELECT datname FROM pg_database WHERE left(datname, length($1)) = $1 ORDER BY datname");
        command.Parameters.AddWithValue(Prefix);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync())
            names.Add(reader.GetString(0));
        return names;
    }
}

internal static class MigratorTestSupport
{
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
