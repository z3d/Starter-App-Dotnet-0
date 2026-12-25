using Npgsql;

namespace StarterApp.DbMigrator;

// The journal knows a script by its name, so a renamed script would run again. Each rename here is made in the journal before any script runs.
// An entry is the script's old name and the name it has in this build, both as file names (0001_Expand_Things.sql) or both as whole journal names.
public static class RenamedScripts
{
    public static readonly IReadOnlyList<(string Old, string New)> All = [];

    public static IReadOnlyList<string> Failures(IReadOnlyCollection<string> scriptNames, IReadOnlyList<(string Old, string New)> renames)
    {
        ArgumentNullException.ThrowIfNull(scriptNames);
        ArgumentNullException.ThrowIfNull(renames);

        var failures = new List<string>();
        foreach (var (old, @new) in renames)
        {
            if (string.IsNullOrWhiteSpace(old) || string.IsNullOrWhiteSpace(@new) || old == @new)
                failures.Add($"lists '{old}' to '{@new}', which is no rename");
            else if (IsFileName(old) != IsFileName(@new))
                failures.Add($"lists '{old}' to '{@new}': give both as file names or both as whole journal names");
            else if (!scriptNames.Any(name => Names(name, @new)))
                failures.Add($"lists '{old}' to '{@new}', but this build has no script named {@new}. Give each old name the name its script has now: a script renamed twice is two entries that end at the same name");
            else if (scriptNames.Count(name => Names(name, @new)) > 1)
                failures.Add($"lists '{old}' to '{@new}', but {scriptNames.Count(name => Names(name, @new))} scripts of this build have that file name. Give both as whole journal names");
            else if (scriptNames.Any(name => Names(name, old)))
                failures.Add($"lists '{old}' as an old name, but this build still has a script of that name. Two scripts cannot swap names, and a name given up cannot be given to another script");
        }

        failures.AddRange(renames.GroupBy(rename => rename.Old, StringComparer.Ordinal)
            .Where(sameOld => sameOld.Count() > 1)
            .Select(sameOld => $"lists '{sameOld.Key}' as an old name {sameOld.Count()} times"));
        return failures;
    }

    public static int Apply(NpgsqlConnection connection, IReadOnlyCollection<string> scriptNames, IReadOnlyList<(string Old, string New)> renames)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(scriptNames);
        ArgumentNullException.ThrowIfNull(renames);

        using (var exists = connection.CreateCommand())
        {
            exists.CommandText = "SELECT to_regclass('public.schemaversions') IS NOT NULL";
            if (exists.ExecuteScalar() is not true)
                return 0;
        }

        // One transaction: a list that fails part-way leaves the journal as it was.
        using var transaction = connection.BeginTransaction();
        var renamed = 0;
        foreach (var (old, @new) in renames)
        {
            foreach (var name in scriptNames.Where(name => Names(name, @new)))
            {
                using var rename = connection.CreateCommand();
                rename.Transaction = transaction;
                rename.CommandText = "UPDATE public.schemaversions SET scriptname = @new WHERE scriptname = @old";
                rename.Parameters.AddWithValue("old", name[..^@new.Length] + old);
                rename.Parameters.AddWithValue("new", name);
                renamed += rename.ExecuteNonQuery();
            }
        }

        transaction.Commit();
        if (renamed > 0)
            MigratorLog.Current.Information("Renamed {Count} script(s) in the migration journal", renamed);
        return renamed;
    }

    private static bool Names(string scriptName, string listed) =>
        scriptName == listed || (IsFileName(listed) && scriptName.EndsWith("." + listed, StringComparison.Ordinal));

    private static bool IsFileName(string listed) => listed.Count(character => character == '.') == 1;
}
