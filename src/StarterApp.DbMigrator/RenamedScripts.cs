using Npgsql;

namespace StarterApp.DbMigrator;

// The journal knows a script by its name, so a renamed script would run again. Each rename here is made in the journal before any script runs.
public static class RenamedScripts
{
    public static readonly IReadOnlyList<(string Old, string New)> All = [];

    public static int Apply(NpgsqlConnection connection, IReadOnlyList<(string Old, string New)>? renames = null)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using (var exists = connection.CreateCommand())
        {
            exists.CommandText = "SELECT to_regclass('public.schemaversions') IS NOT NULL";
            if (exists.ExecuteScalar() is not true)
                return 0;
        }

        // One transaction: a list that fails part-way leaves the journal as it was.
        using var transaction = connection.BeginTransaction();
        var renamed = 0;
        foreach (var (old, @new) in renames ?? All)
        {
            using var rename = connection.CreateCommand();
            rename.Transaction = transaction;
            rename.CommandText = """
                UPDATE public.schemaversions
                SET scriptname = left(scriptname, length(scriptname) - length(@old)) || @new
                WHERE scriptname = @old OR right(scriptname, length(@old) + 1) = '.' || @old
                """;
            rename.Parameters.AddWithValue("old", old);
            rename.Parameters.AddWithValue("new", @new);
            renamed += rename.ExecuteNonQuery();
        }

        transaction.Commit();
        if (renamed > 0)
            Log.Information("Renamed {Count} script(s) in the migration journal", renamed);
        return renamed;
    }
}
