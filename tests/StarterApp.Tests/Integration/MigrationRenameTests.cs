using DbUp.Engine;
using static StarterApp.Tests.Integration.MigratorTestSupport;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class MigrationRenameTests
{
    private const string Things = "0001_Expand_Things.sql";
    private const string Orders = "0002_Expand_Orders.sql";
    private const string ThingsRenamed = "0007_Expand_Things.sql";
    private const string OrdersRenamed = "0008_Expand_Orders.sql";
    private const string ThingsSql = "CREATE TABLE things (id int);";
    private const string OrdersSql = "CREATE TABLE orders (id int);";

    private readonly ApiTestFixture _fixture;

    public MigrationRenameTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AListOfRenamesThatFailsPartWay_LeavesTheJournalAsItWas()
    {
        var database = ScratchDatabase(_fixture);
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript(Things, ThingsSql), new SqlScript(Orders, OrdersSql)]));
        await ExecuteAsync(database, $"CREATE FUNCTION refuse_one_name() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN IF NEW.scriptname = '{OrdersRenamed}' THEN RAISE EXCEPTION 'refused for the test'; END IF; RETURN NEW; END $$");
        await ExecuteAsync(database, "CREATE TRIGGER refuse_one_name BEFORE UPDATE ON public.schemaversions FOR EACH ROW EXECUTE FUNCTION refuse_one_name()");

        var refusal = Assert.Throws<PostgresException>(() => DatabaseMigrationEngine.MigrateDatabase(database,
            [new SqlScript(ThingsRenamed, ThingsSql), new SqlScript(OrdersRenamed, OrdersSql)],
            renames: [(Things, ThingsRenamed), (Orders, OrdersRenamed)]));

        Assert.Contains("refused for the test", refusal.Message, StringComparison.Ordinal);
        Assert.Equal([Things, Orders], await JournalAsync(database));
    }
}
