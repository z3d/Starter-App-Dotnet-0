using DbUp.Engine;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class MigrationScratchDatabasesTests
{
    private readonly ApiTestFixture _fixture;

    public MigrationScratchDatabasesTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AScratchDatabase_IsDroppedWhenItsTestEnds_EvenWithAConnectionStillOpenToIt()
    {
        await using var databases = new ScratchDatabases(_fixture);
        var database = databases.Create();
        var name = new NpgsqlConnectionStringBuilder(database).Database!;
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(database, [new SqlScript("0001_Expand_Table.sql", "CREATE TABLE t (id int);")]));
        await using var dataSource = NpgsqlDataSource.Create(database);
        await using var stillOpen = await dataSource.OpenConnectionAsync();
        Assert.Contains(name, await ScratchDatabases.LeftBehindAsync(_fixture.ConnectionString));

        await databases.DisposeAsync();

        Assert.DoesNotContain(name, await ScratchDatabases.LeftBehindAsync(_fixture.ConnectionString));
    }
}
