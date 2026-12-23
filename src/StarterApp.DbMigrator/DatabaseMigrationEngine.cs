using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DbUp.Engine;
using Npgsql;

namespace StarterApp.DbMigrator;

public static class DatabaseMigrationEngine
{
    // Any number works, as long as every migrator run against this database uses the same one.
    public const long MigrationLockKey = 0x5374_6172_7465_724D;

    public const string NoTransactionHeader = "-- migrator: no-transaction";

    public static bool MigrateDatabase(string connectionString, Assembly scriptsAssembly, MigrationSessionOptions? session = null) =>
        MigrateDatabase(connectionString, EmbeddedScripts(scriptsAssembly), session);

    public static bool MigrateDatabase(string connectionString, IReadOnlyList<SqlScript> scripts, MigrationSessionOptions? session = null)
    {
        var upgradeLog = new SerilogUpgradeLog(Log.Logger);

        try
        {
            // Unpooled, like the script connections: the connection that creates the database goes to the server's own database, and a pooled
            // one would stay open there, idle, after the run.
            EnsureDatabase.For.PostgresqlDatabase(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString, upgradeLog);
        }
        catch (PostgresException created) when (created.SqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation)
        {
            // Another run created the database between this run's check and its CREATE DATABASE.
        }

        // Two runs at once (a retried deploy job) would both see the same scripts pending. The second waits here, then finds nothing to do.
        // The lock belongs to the session, so closing the connection releases it even if the upgrade throws.
        using var dataSource = NpgsqlDataSource.Create(connectionString);
        using var lockConnection = dataSource.OpenConnection();
        Log.Information("Waiting for the migration lock");
        AcquireMigrationLock(lockConnection);
        Log.Information("Migration lock acquired");

        if (ReportInvalidIndexes(lockConnection) || ReportRenumberedScripts(lockConnection, scripts))
            return false;

        session ??= MigrationSessionOptions.Default;
        var applied = 0;

        foreach (var segment in Segments(scripts))
        {
            var lockTimeout = segment.InTransaction ? session.LockTimeout : session.NoTransactionLockTimeout;
            // A concurrent build waits for locks up to three times, and each wait counts against statement_timeout.
            var statementTimeout = segment.InTransaction ? session.StatementTimeout : session.StatementTimeout + 3 * session.NoTransactionLockTimeout;
            var builder = DeployChanges.To
                .PostgresqlDatabase(WithSessionTimeouts(connectionString, lockTimeout, statementTimeout))
                .WithScripts(segment.Scripts)
                .LogTo(upgradeLog);
            builder = segment.InTransaction ? builder.WithTransactionPerScript() : builder.WithoutTransaction();

            var result = builder.Build().PerformUpgrade();
            applied += result.Scripts.Count();

            if (!result.Successful)
            {
                Log.Error(result.Error,
                    "Database migration failed while running {Script}; the scripts before it are applied. A lock wait over {LockTimeout} or a statement over {StatementTimeout} fails the script (Migrator:LockTimeout, or Migrator:NoTransactionLockTimeout for a script outside a transaction; Migrator:StatementTimeout)",
                    result.ErrorScript?.Name ?? "<no script>", lockTimeout, session.StatementTimeout);
                ReportInvalidIndexes(lockConnection);
                return false;
            }
        }

        if (ReportInvalidIndexes(lockConnection))
            return false;

        Log.Information("Database migration applied {ScriptCount} script(s)", applied);
        return true;
    }

    // A blocking pg_advisory_lock holds a snapshot while it waits, and a CREATE INDEX CONCURRENTLY in the run holding the lock waits for that snapshot.
    private static void AcquireMigrationLock(NpgsqlConnection connection)
    {
        using var acquire = connection.CreateCommand();
        acquire.CommandText = "SELECT pg_try_advisory_lock(@key)";
        acquire.Parameters.AddWithValue("key", MigrationLockKey);
        while (!(bool)acquire.ExecuteScalar()!)
            Thread.Sleep(LockPollInterval);
    }

    private static readonly TimeSpan LockPollInterval = TimeSpan.FromSeconds(1);

    // A CREATE INDEX CONCURRENTLY that failed leaves the index behind INVALID, and IF NOT EXISTS would then journal its script as applied.
    private static bool ReportInvalidIndexes(NpgsqlConnection connection)
    {
        var invalid = new List<(string Index, int? BuiltBy)>();
        using (var command = connection.CreateCommand())
        {
            // An index is INVALID while a concurrent build is still running too, including one a crashed run's server process carries on with.
            command.CommandText = """
                SELECT format('%I.%I', n.nspname, c.relname), (SELECT p.pid FROM pg_stat_progress_create_index p WHERE p.index_relid = i.indexrelid LIMIT 1)
                FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE NOT i.indisvalid ORDER BY 1
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
                invalid.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt32(1)));
        }

        foreach (var (index, builtBy) in invalid)
        {
            if (builtBy is { } pid)
                Log.Error("Index {Index:l} is being built by another session (pid {Pid}); nothing was run. Wait for that build to finish and migrate again", index, pid);
            else
                Log.Error("Index {Index:l} is INVALID (a concurrent build failed part-way) and nothing was run; no script can run to drop it while it is there. Run DROP INDEX CONCURRENTLY {Index:l} as the migrator's login and migrate again, and the script that builds it runs again; if that script is already journalled, build the index in a new script", index, index);
        }

        return invalid.Count > 0;
    }

    private static readonly Regex ScriptFile = new(@"(?:^|\.)(?<file>(?<number>\d{4})_[^.]*\.sql)$", RegexOptions.IgnoreCase);

    private static bool ReportRenumberedScripts(NpgsqlConnection connection, IReadOnlyList<SqlScript> scripts)
    {
        using (var exists = connection.CreateCommand())
        {
            exists.CommandText = "SELECT to_regclass('public.schemaversions') IS NOT NULL";
            if (!(bool)exists.ExecuteScalar()!)
                return false;
        }

        var journalled = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT scriptname FROM public.schemaversions";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                journalled.Add(reader.GetString(0));
        }

        var journalledNames = journalled.ToHashSet(StringComparer.Ordinal);
        var clashes = (
            from script in scripts
            where !journalledNames.Contains(script.Name)
            let built = ScriptFile.Match(script.Name)
            where built.Success
            from entry in journalled
            let recorded = ScriptFile.Match(entry)
            where recorded.Success && recorded.Groups["number"].Value == built.Groups["number"].Value
            select (Recorded: entry, Built: script.Name, SameFile: recorded.Groups["file"].Value == built.Groups["file"].Value)).ToList();

        foreach (var (recorded, built, sameFile) in clashes)
        {
            if (sameFile)
                Log.Error("The migration journal records {Recorded:l}, which this build names {Built:l}: the scripts were renamed (their namespace or folder), and DbUp would run every one again. Nothing was run. A renamed script needs its journal row renamed by hand, or the old name kept", recorded, built);
            else
                Log.Error("The migration journal records {Recorded:l} under the number this build gives {Built:l}: the database holds a migration history this build does not have, and nothing was run. For a local persistent container, remove its volume and migrate again", recorded, built);
        }

        return clashes.Count > 0;
    }

    public static bool Migrate(string connectionString, MigrationSessionOptions? session = null)
    {
        return MigrateDatabase(connectionString, Assembly.GetExecutingAssembly(), session);
    }

    public static bool RunsOutsideATransaction(string sql) =>
        sql.TrimStart('﻿', ' ', '\t', '\r', '\n').StartsWith(NoTransactionHeader, StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<SqlScript> EmbeddedScripts(Assembly assembly) =>
        assembly.GetManifestResourceNames()
            .Where(name => name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                return SqlScript.FromStream(name, stream, Encoding.UTF8);
            })
            .ToList();

    private static string WithSessionTimeouts(string connectionString, TimeSpan lockTimeout, TimeSpan statementTimeout)
    {
        // A pooled connection would stay open, idle, after the run: one per segment's settings, in every database a process migrates.
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        var timeouts = string.Create(CultureInfo.InvariantCulture,
            $"-c lock_timeout={(long)lockTimeout.TotalMilliseconds} -c statement_timeout={Math.Min((long)statementTimeout.TotalMilliseconds, int.MaxValue)}");
        builder.Options = string.IsNullOrWhiteSpace(builder.Options) ? timeouts : $"{builder.Options} {timeouts}";
        return builder.ConnectionString;
    }

    private static IEnumerable<(bool InTransaction, List<SqlScript> Scripts)> Segments(IReadOnlyList<SqlScript> scripts)
    {
        var current = new List<SqlScript>();
        var inTransaction = true;
        foreach (var script in scripts.OrderBy(script => script.Name, StringComparer.Ordinal))
        {
            var scriptInTransaction = !RunsOutsideATransaction(script.Contents);
            if (current.Count > 0 && scriptInTransaction != inTransaction)
            {
                yield return (inTransaction, current);
                current = [];
            }

            inTransaction = scriptInTransaction;
            current.Add(script);
        }

        if (current.Count > 0)
            yield return (inTransaction, current);
    }
}
