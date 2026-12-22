using System.Globalization;
using DbUp.Engine;
using static StarterApp.Tests.Integration.MigratorTestSupport;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public partial class MigrationJournalTests
{
    private readonly ApiTestFixture _fixture;

    public MigrationJournalTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [GeneratedRegex(@"^(?<prefix>.*\.)(?<number>\d{4})_(?<rest>[^.]+\.sql)$")]
    private static partial Regex EmbeddedScriptName();

    [Fact]
    public async Task AJournalThatGivesABuildScriptsNumberToAnotherName_IsRefusedBeforeAnyScriptRuns_AndBothNamesAreLogged()
    {
        var (scripts, last, match) = BuildScripts();
        var localName = $"{match.Groups["prefix"].Value}{match.Groups["number"].Value}_Expand_FromARenumberedLocalBranch.sql";
        var database = ScratchDatabase(_fixture);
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
        var database = ScratchDatabase(_fixture);
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, scripts.Where(script => script != last).ToList()));
        await RecordAsAppliedAsync(database, aheadName);

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, typeof(DatabaseMigrationEngine).Assembly));
        Assert.Equal(scripts.Select(script => script.Name).Append(aheadName).Order(StringComparer.Ordinal), await JournalAsync(database));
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
