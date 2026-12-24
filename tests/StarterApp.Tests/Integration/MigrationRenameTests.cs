using DbUp.Engine;
using static StarterApp.Tests.Integration.MigratorTestSupport;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed class MigrationRenameTests : IAsyncDisposable
{
    private const string Things = "0001_Expand_Things.sql";
    private const string Orders = "0002_Expand_Orders.sql";
    private const string ThingsRenamed = "0007_Expand_Things.sql";
    private const string OrdersRenamed = "0008_Expand_Orders.sql";
    private const string ThingsSql = "CREATE TABLE things (id int);";
    private const string OrdersSql = "CREATE TABLE orders (id int);";

    private readonly ScratchDatabases _databases;

    public MigrationRenameTests(ApiTestFixture fixture)
    {
        _databases = new ScratchDatabases(fixture);
    }

    public ValueTask DisposeAsync() => _databases.DisposeAsync();

    [Fact]
    public async Task AListOfRenamesThatFailsPartWay_LeavesTheJournalAsItWas()
    {
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript(Things, ThingsSql), new SqlScript(Orders, OrdersSql)]));
        await ExecuteAsync(database, $"CREATE FUNCTION refuse_one_name() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.scriptname = '{OrdersRenamed}' THEN RAISE EXCEPTION 'refused for the test'; END IF; RETURN NEW; END $$");
        await ExecuteAsync(database, "CREATE TRIGGER refuse_one_name BEFORE UPDATE ON public.schemaversions FOR EACH ROW EXECUTE FUNCTION refuse_one_name()");

        var refusal = Assert.Throws<PostgresException>(() => DatabaseMigrationEngine.MigrateDatabase(database,
            [new SqlScript(ThingsRenamed, ThingsSql), new SqlScript(OrdersRenamed, OrdersSql)],
            renames: [(Things, ThingsRenamed), (Orders, OrdersRenamed)]));

        Assert.Contains("refused for the test", refusal.Message, StringComparison.Ordinal);
        Assert.Equal([Things, Orders], await JournalAsync(database));
    }

    public static TheoryData<string, (string Old, string New)[]> ListsThatCannotBeApplied => new()
    {
        { "a swap", [(Things, Orders), (Orders, Things)] },
        { "a chain", [(Things, ThingsRenamed), (ThingsRenamed, Orders)] },
        { "a new name no script has", [(ThingsRenamed, "0009_Expand_Nothing.sql")] },
        { "an old name a script still has", [(Things, Orders)] },
        { "an old name listed twice", [(ThingsRenamed, Things), (ThingsRenamed, Orders)] },
    };

    [Theory]
    [MemberData(nameof(ListsThatCannotBeApplied))]
    public async Task AListThatCannotBeApplied_IsRefusedBeforeAnythingRuns_AndTheLogNamesTheScript(string what, (string Old, string New)[] renames)
    {
        var database = _databases.Create();
        SqlScript[] build = [new(Things, ThingsSql), new(Orders, OrdersSql)];
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, build));

        bool migrated;
        string log;
        using (var capture = new MigratorLogCapture())
        {
            migrated = DatabaseMigrationEngine.MigrateDatabase(database, [.. build, new SqlScript("0003_Expand_Later.sql", "CREATE TABLE later (id int);")], renames: renames);
            log = capture.Text;
        }

        Assert.False(migrated, $"{what} must be refused");
        Assert.Equal([Things, Orders], await JournalAsync(database));
        Assert.False(await ScalarAsync<bool>(database, "SELECT to_regclass('later') IS NOT NULL"), "no script may run when the list of renames is refused");
        Assert.Contains("RenamedScripts", log, StringComparison.Ordinal);
        Assert.Contains(renames[^1].Old, log, StringComparison.Ordinal);
        Assert.DoesNotContain("Waiting for the migration lock", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABareOldName_IsRenamedOnlyUnderTheNamespaceOfTheBuildsOwnScript()
    {
        const string elsewhere = "Another.Assembly.Scripts." + Things;
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript("Build.Scripts." + Things, ThingsSql)]));
        await ExecuteAsync(database, $"INSERT INTO public.schemaversions (scriptname, applied) VALUES ('{elsewhere}', now())");

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript("Build.Scripts." + ThingsRenamed, ThingsSql)], renames: [(Things, ThingsRenamed)]));

        Assert.Equal([elsewhere, "Build.Scripts." + ThingsRenamed], await JournalAsync(database));
    }

    [Fact]
    public async Task AScriptMovedToAnotherNamespace_IsRenamedByItsWholeName_AndNotRunAgain()
    {
        var database = _databases.Create();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript("Old.Scripts." + Things, ThingsSql)]));

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript("New.Scripts." + Things, ThingsSql)], renames: [("Old.Scripts." + Things, "New.Scripts." + Things)]));

        Assert.Equal(["New.Scripts." + Things], await JournalAsync(database));
    }
}
