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

    // Held shared by every session that is running a script, for as long as that session lasts. A run that takes the migration lock waits
    // until nobody holds it, so it never starts while a script of a run that lost its lock is still going.
    public const long ScriptLockKey = MigrationLockKey + 1;

    public const string NoTransactionHeader = "-- migrator: no-transaction";

    public static bool MigrateDatabase(string connectionString, Assembly scriptsAssembly, MigrationSessionOptions? session = null) =>
        MigrateDatabase(connectionString, EmbeddedScripts(scriptsAssembly), session, RenamedScripts.All);

    // RenamedScripts.All is the embedded scripts' own list; a caller with scripts of its own gives its own renames, or none.
    public static bool MigrateDatabase(string connectionString, IReadOnlyList<SqlScript> scripts, MigrationSessionOptions? session = null, IReadOnlyList<(string Old, string New)>? renames = null)
    {
        renames ??= [];
        var scriptNames = scripts.Select(script => script.Name).ToList();
        var unusable = RenamedScripts.Failures(scriptNames, renames);
        foreach (var failure in unusable)
            MigratorLog.Current.Error("RenamedScripts {Failure:l}. Nothing was run; correct the list", failure);
        if (unusable.Count > 0)
            return false;

        var upgradeLog = new SerilogUpgradeLog(MigratorLog.Current);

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
        MigratorLog.Current.Information("Waiting for the migration lock");
        AcquireMigrationLock(lockConnection);
        WaitForScriptsStillRunning(lockConnection);
        var guard = LockGuard(lockConnection);
        MigratorLog.Current.Information("Migration lock acquired");
        RenamedScripts.Apply(lockConnection, scriptNames, renames);

        if (ReportInvalidIndexes(lockConnection) || ReportRenumberedScripts(lockConnection, scripts))
            return false;

        session ??= MigrationSessionOptions.Default;
        var applied = 0;

        foreach (var segment in Segments(scripts))
        {
            var lockTimeout = WholeMilliseconds(segment.InTransaction ? session.LockTimeout : session.NoTransactionLockTimeout);
            // A concurrent build waits for locks up to three times, and each wait counts against statement_timeout.
            var statementTimeout = segment.InTransaction ? session.StatementTimeout : session.StatementTimeout + 3 * session.NoTransactionLockTimeout;
            statementTimeout = WholeMilliseconds(statementTimeout > LongestTimeout ? LongestTimeout : statementTimeout);
            var builder = DeployChanges.To
                .PostgresqlDatabase(WithSessionTimeouts(connectionString, lockTimeout, statementTimeout))
                .WithScripts(segment.Scripts.Select(script => new SqlScript(script.Name, guard + script.Contents)))
                .LogTo(upgradeLog);
            builder = segment.InTransaction ? builder.WithTransactionPerScript() : builder.WithoutTransaction();

            var result = builder.Build().PerformUpgrade();
            applied += result.Scripts.Count();

            if (!result.Successful)
            {
                MigratorLog.Current.Error(result.Error,
                    "Database migration failed while running {Script}; the scripts before it are applied. A lock wait over {LockTimeout} or a statement over {StatementTimeout} fails the script (Migrator:LockTimeout, or Migrator:NoTransactionLockTimeout for a script outside a transaction; Migrator:StatementTimeout, which for a script outside a transaction has three of its lock waits added)",
                    result.ErrorScript?.Name ?? "<no script>", lockTimeout, statementTimeout);
                ReportInvalidIndexes(lockConnection);
                return false;
            }
        }

        if (ReportInvalidIndexes(lockConnection))
            return false;

        MigratorLog.Current.Information("Database migration applied {ScriptCount} script(s)", applied);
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

    private static readonly TimeSpan LongestTimeout = TimeSpan.FromMilliseconds(int.MaxValue);

    private static TimeSpan WholeMilliseconds(TimeSpan timeout) => TimeSpan.FromMilliseconds((long)timeout.TotalMilliseconds);

    // The migration lock is the lock session's, and the scripts run on other sessions. If the lock session is lost while a script runs, the
    // lock is free though the script is still going, and the script is not in the journal yet: the run that takes the lock next would apply
    // it a second time. So a script's session holds ScriptLockKey shared, and the run that takes the migration lock waits here until it can
    // take that key alone, which is when no script is running. Polled, like the migration lock, so the wait holds no snapshot.
    private static void WaitForScriptsStillRunning(NpgsqlConnection connection)
    {
        using var alone = connection.CreateCommand();
        alone.CommandText = "SELECT pg_try_advisory_lock(@key)";
        alone.Parameters.AddWithValue("key", ScriptLockKey);
        var said = false;
        while (!(bool)alone.ExecuteScalar()!)
        {
            if (!said)
                MigratorLog.Current.Warning("A script of another migration run is still running though that run no longer holds the migration lock (its lock connection was lost); waiting for the script to finish");
            said = true;
            Thread.Sleep(LockPollInterval);
        }

        using var release = connection.CreateCommand();
        release.CommandText = "SELECT pg_advisory_unlock(@key)";
        release.Parameters.AddWithValue("key", ScriptLockKey);
        release.ExecuteScalar();
    }

    // Put in front of every script. The script's session first takes ScriptLockKey shared, then checks that this run's lock session still
    // holds the migration lock. If it does, no other run holds it, and one that takes it later waits for this session. If it does not, the
    // script fails before it changes anything, and the run stops: it applies nothing once it has lost the lock.
    private static string LockGuard(NpgsqlConnection lockConnection)
    {
        using var who = lockConnection.CreateCommand();
        who.CommandText = "SELECT pid, backend_start::text FROM pg_stat_activity WHERE pid = pg_backend_pid()";
        using var reader = who.ExecuteReader();
        reader.Read();
        var (pid, started) = (reader.GetInt32(0), reader.GetString(1));
        var (high, low) = ((uint)((ulong)MigrationLockKey >> 32), (uint)((ulong)MigrationLockKey & 0xFFFF_FFFF));
        return string.Create(CultureInfo.InvariantCulture, $"""
            SELECT pg_advisory_lock_shared({ScriptLockKey});
            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid
                    WHERE l.locktype = 'advisory' AND l.granted AND l.mode = 'ExclusiveLock' AND l.objsubid = 1
                      AND l.classid = '{high}'::oid AND l.objid = '{low}'::oid
                      AND l.database = (SELECT oid FROM pg_database WHERE datname = current_database())
                      AND l.pid = {pid} AND a.backend_start = '{started}'::timestamptz) THEN
                    RAISE EXCEPTION 'This migration run no longer holds the migration lock: its lock connection was lost. It runs nothing more; migrate again.';
                END IF;
            END
            $$;

            """);
    }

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
                MigratorLog.Current.Error("Index {Index:l} is being built by another session (pid {Pid}); nothing was run. Wait for that build to finish and migrate again", index, pid);
            else
                MigratorLog.Current.Error("Index {Index:l} is INVALID (a concurrent build failed part-way) and nothing was run; no script can run to drop it while it is there. Run DROP INDEX CONCURRENTLY {Index:l} as the migrator's login and migrate again, and the script that builds it runs again; if that script is already journalled, build the index in a new script", index, index);
        }

        return invalid.Count > 0;
    }

    private static readonly Regex ScriptFile = new(@"(?:^|\.)(?<file>(?<number>\d{4})_[^.]*\.sql)$", RegexOptions.IgnoreCase);

    // Runs after RenamedScripts.Apply, so a rename listed there is already in the journal and is not refused.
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
                MigratorLog.Current.Error("The migration journal records {Recorded:l}, which this build names {Built:l}: the scripts were renamed (their namespace or folder), and DbUp would run every one again. Nothing was run. List the rename in RenamedScripts, or keep the old name", recorded, built);
            else
                MigratorLog.Current.Error("The migration journal records {Recorded:l} under the number this build gives {Built:l}: the database holds a migration history this build does not have, and nothing was run. A script renumbered on purpose is listed in RenamedScripts; for a local persistent container, remove its volume and migrate again", recorded, built);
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
            $"-c lock_timeout={(long)lockTimeout.TotalMilliseconds} -c statement_timeout={(long)statementTimeout.TotalMilliseconds}");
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
