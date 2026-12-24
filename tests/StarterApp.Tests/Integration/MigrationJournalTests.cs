using System.Globalization;
using DbUp.Engine;
using static StarterApp.Tests.Integration.MigratorTestSupport;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed partial class MigrationJournalTests : IAsyncDisposable
{
    private readonly ScratchDatabases _databases;

    public MigrationJournalTests(ApiTestFixture fixture)
    {
        _databases = new ScratchDatabases(fixture);
    }

    public ValueTask DisposeAsync() => _databases.DisposeAsync();

    [GeneratedRegex(@"^(?<prefix>.*\.)(?<number>\d{4})_(?<rest>[^.]+\.sql)$")]
    private static partial Regex EmbeddedScriptName();

    [Fact]
    public async Task AJournalThatGivesABuildScriptsNumberToAnotherName_IsRefusedBeforeAnyScriptRuns_AndBothNamesAreLogged()
    {
        var (scripts, last, match) = BuildScripts();
        var localName = $"{match.Groups["prefix"].Value}{match.Groups["number"].Value}_Expand_FromARenumberedLocalBranch.sql";
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, scripts.Where(script => script != last).ToList()));
        await RecordAsAppliedAsync(database, localName);
        var journalBefore = await JournalAsync(database);

        bool refused;
        string log;
        using (var capture = new MigratorLogCapture())
        {
            refused = !DatabaseMigrationEngine.MigrateDatabase(database, typeof(DatabaseMigrationEngine).Assembly);
            log = capture.Text;
        }

        Assert.True(refused, $"the journal records {localName} under the number the build gives {last.Name}; the migrator must refuse");
        Assert.Equal(journalBefore, await JournalAsync(database));
        Assert.DoesNotContain(last.Name, await JournalAsync(database));
        Assert.Contains(FileName(localName), log);
        Assert.Contains(FileName(last.Name), log);
        Assert.Contains("history", log, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("volume", log, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AJournalThatIsOnlyAheadOfTheBuild_IsAccepted_AndThePendingScriptsRun()
    {
        var (scripts, last, match) = BuildScripts();
        var aheadNumber = (int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture) + 1).ToString("D4", CultureInfo.InvariantCulture);
        var aheadName = $"{match.Groups["prefix"].Value}{aheadNumber}_Expand_FromALocalBranchAhead.sql";
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, scripts.Where(script => script != last).ToList()));
        await RecordAsAppliedAsync(database, aheadName);

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, typeof(DatabaseMigrationEngine).Assembly));
        Assert.Equal(scripts.Select(script => script.Name).Append(aheadName).Order(StringComparer.Ordinal), await JournalAsync(database));
    }

    [Fact]
    public async Task AClashingRow_ForANumberWhoseBuildScriptIsJournalledUnderItsOwnName_IsAccepted()
    {
        const string prefix = "StarterApp.DbMigrator.Scripts.";
        const string first = prefix + "0001_Expand_Things.sql";
        const string second = prefix + "0002_Expand_Orders.sql";
        const string sameNumber = prefix + "0001_Expand_FromAnotherBranch.sql";
        SqlScript things = new(first, "CREATE TABLE things (id int);");
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [things]));
        await RecordAsAppliedAsync(database, sameNumber);

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [things, new SqlScript(second, "CREATE TABLE orders (id int);")]));
        Assert.Equal([sameNumber, first, second], await JournalAsync(database));
        Assert.True(await ScalarAsync<bool>(database, "SELECT to_regclass('orders') IS NOT NULL"));
    }

    [Fact]
    public async Task AListedRename_WhoseOldNumberTheBuildGivesAnotherScript_IsRenamedFirst_AndNothingRunsAgain()
    {
        const string prefix = "StarterApp.DbMigrator.Scripts.";
        const string oldName = prefix + "0005_Expand_AddThings.sql";
        const string newName = prefix + "0009_Expand_AddThings.sql";
        const string buildsOwn0005 = prefix + "0005_Expand_AddOrders.sql";
        const string thingsSql = "CREATE TABLE IF NOT EXISTS things (id int); INSERT INTO things VALUES (1);";
        (string Old, string New)[] renames = [("0005_Expand_AddThings.sql", "0009_Expand_AddThings.sql")];
        SqlScript[] build = [new(buildsOwn0005, "CREATE TABLE orders (id int);"), new(newName, thingsSql)];
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript(oldName, thingsSql)]));

        Assert.False(DatabaseMigrationEngine.MigrateDatabase(database, build), "without the rename listed, the journal clashes with the build on 0005 and the run is refused");
        Assert.Equal([oldName], await JournalAsync(database));

        bool migrated;
        string log;
        using (var capture = new MigratorLogCapture())
        {
            migrated = DatabaseMigrationEngine.MigrateDatabase(database, build, renames: renames);
            log = capture.Text;
        }

        Assert.True(migrated, log);
        Assert.Equal([buildsOwn0005, newName], await JournalAsync(database));
        Assert.Equal(1L, await ScalarAsync<long>(database, "SELECT count(*) FROM things"));
        Assert.True(await ScalarAsync<bool>(database, "SELECT to_regclass('orders') IS NOT NULL"));
        Assert.Contains("Renamed 1 script(s) in the migration journal", log, StringComparison.Ordinal);
    }

    private static (List<SqlScript> Scripts, SqlScript Last, Match Match) BuildScripts()
    {
        var scripts = DatabaseMigrationEngine.EmbeddedScripts(typeof(DatabaseMigrationEngine).Assembly).OrderBy(script => script.Name, StringComparer.Ordinal).ToList();
        Assert.True(scripts.Count >= 2, "the build embeds fewer than two scripts");
        Assert.All(scripts, script => Assert.Matches(EmbeddedScriptName(), script.Name));
        var last = scripts[^1];
        return (scripts, last, EmbeddedScriptName().Match(last.Name));
    }

    private static string FileName(string scriptName) => EmbeddedScriptName().Match(scriptName) is var match && match.Success
        ? match.Groups["number"].Value + "_" + match.Groups["rest"].Value
        : scriptName;

    private static async Task RecordAsAppliedAsync(string database, string scriptName)
    {
        await using var dataSource = NpgsqlDataSource.Create(database);
        await using var command = dataSource.CreateCommand("INSERT INTO public.schemaversions (scriptname, applied) VALUES (@name, now())");
        command.Parameters.AddWithValue("name", scriptName);
        await command.ExecuteNonQueryAsync();
    }
}
