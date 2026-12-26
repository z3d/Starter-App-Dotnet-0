using DbUp.Engine;

namespace StarterApp.Tests.Integration;

[Trait("Category", "Integration")]
[Collection("Integration Tests")]
public class EnumCheckMigrationSecondAuthorTests : IAsyncDisposable
{
    private const string AddsTheCheck = "0015_Expand_CheckOrderStatus.sql";
    private const string ValidatesTheCheck = "0016_Expand_ValidateOrderStatus.sql";
    private const string Rows = "SELECT count(*) || ' ' || md5(string_agg(o.xmin::text || o::text, ';' ORDER BY o.id)) FROM orders o";

    private readonly ApiTestFixture _fixture;
    private readonly ScratchDatabases _databases;

    public EnumCheckMigrationSecondAuthorTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _databases = new ScratchDatabases(fixture);
    }

    public ValueTask DisposeAsync() => _databases.DisposeAsync();

    [Fact]
    public async Task OrdersInEveryStatus_AreKeptAsTheyWere_AndTheCheckIsValidated()
    {
        var (migrator, superuser) = await DatabaseBeforeTheCheckAsync();
        foreach (var status in Enum.GetNames<OrderStatus>())
            await OrderAsync(superuser, status);
        var before = await MigratorTestSupport.ScalarAsync<string>(superuser, Rows);
        Assert.StartsWith($"{Enum.GetNames<OrderStatus>().Length} ", before, StringComparison.Ordinal);

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(migrator, Scripts()));

        Assert.Equal(before, await MigratorTestSupport.ScalarAsync<string>(superuser, Rows));
        Assert.True(await ValidatedAsync(superuser));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("Pending,Shipped")]
    [InlineData("pending")]
    public async Task AnOrderInNoStatus_StopsTheValidation_AndTheRunSucceedsOnceItIsCorrected(string bad)
    {
        var (migrator, superuser) = await DatabaseBeforeTheCheckAsync();
        await OrderAsync(superuser, "Pending");
        var wrong = await OrderAsync(superuser, bad);
        var before = await MigratorTestSupport.ScalarAsync<string>(superuser, Rows);

        string log;
        using (var capture = new MigratorLogCapture())
        {
            Assert.False(DatabaseMigrationEngine.MigrateDatabase(migrator, Scripts()));
            log = capture.Text;
        }

        Assert.Contains("ck_orders_status", log, StringComparison.Ordinal);
        Assert.Contains("\"orders\"", log, StringComparison.Ordinal);
        Assert.Contains(ValidatesTheCheck, log, StringComparison.Ordinal);
        Assert.Equal(before, await MigratorTestSupport.ScalarAsync<string>(superuser, Rows));
        var journal = await MigratorTestSupport.JournalAsync(superuser);
        Assert.Contains(journal, name => name.EndsWith(AddsTheCheck, StringComparison.Ordinal));
        Assert.DoesNotContain(journal, name => name.EndsWith(ValidatesTheCheck, StringComparison.Ordinal));
        Assert.False(await ValidatedAsync(superuser));
        Assert.Equal("ck_orders_status", (await Assert.ThrowsAsync<PostgresException>(() => OrderAsync(superuser, bad))).ConstraintName);

        await MigratorTestSupport.ExecuteAsync(superuser, $"UPDATE orders SET status = 'Confirmed' WHERE id = '{wrong}'");
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(migrator, Scripts()));

        Assert.True(await ValidatedAsync(superuser));
        Assert.Equal("Confirmed,Pending", await MigratorTestSupport.ScalarAsync<string>(superuser, "SELECT string_agg(status, ',' ORDER BY status) FROM orders"));
    }

    [Fact]
    public async Task OnceMigrated_AnOrderTakesEveryStatus_AndNoNumberListOrOtherSpelling()
    {
        var (migrator, superuser) = await DatabaseBeforeTheCheckAsync();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(migrator, Scripts()));

        foreach (var status in Enum.GetNames<OrderStatus>())
            await OrderAsync(superuser, status);

        foreach (var bad in new[] { "0", "1", "Pending,Shipped", "Pending, Shipped", "pending", "Pending ", "" })
        {
            var inserted = await Assert.ThrowsAsync<PostgresException>(() => OrderAsync(superuser, bad));
            var updated = await Assert.ThrowsAsync<PostgresException>(() => MigratorTestSupport.ExecuteAsync(superuser, $"UPDATE orders SET status = '{bad}'"));
            Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_orders_status"), (inserted.SqlState, inserted.ConstraintName));
            Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_orders_status"), (updated.SqlState, updated.ConstraintName));
        }
    }

    [Fact]
    public async Task TheValidation_DoesNotWaitForAnOrderBeingWritten()
    {
        var (migrator, superuser) = await DatabaseBeforeTheCheckAsync();
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(migrator, Scripts().Where(script => !script.Name.EndsWith(ValidatesTheCheck, StringComparison.Ordinal)).ToList()));
        await using var dataSource = NpgsqlDataSource.Create(superuser);
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var open = await connection.BeginTransactionAsync();
        await using (var write = new NpgsqlCommand("INSERT INTO orders (id, customer_id, status, owner_subject, tenant_id) SELECT gen_random_uuid(), min(id), 'Pending', 'owner', 'tenant' FROM customers", connection, open))
            await write.ExecuteNonQueryAsync();

        Assert.True(DatabaseMigrationEngine.MigrateDatabase(migrator, Scripts(), new MigrationSessionOptions(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1))));

        await open.CommitAsync();
        Assert.True(await ValidatedAsync(superuser));
    }

    private async Task<(string Migrator, string Superuser)> DatabaseBeforeTheCheckAsync()
    {
        var migrator = _databases.Create();
        var superuser = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString) { Database = new NpgsqlConnectionStringBuilder(migrator).Database }.ConnectionString;
        var before = Scripts().TakeWhile(script => !script.Name.EndsWith(AddsTheCheck, StringComparison.Ordinal)).ToList();
        Assert.True(before.Count > 0 && before.Count < Scripts().Count);
        Assert.True(DatabaseMigrationEngine.MigrateDatabase(migrator, before));
        await MigratorTestSupport.ExecuteAsync(superuser, "INSERT INTO customers (name, email, owner_subject, tenant_id) VALUES ('Before', 'before@example.com', 'owner', 'tenant')");
        return (migrator, superuser);
    }

    private static List<SqlScript> Scripts() =>
        [.. DatabaseMigrationEngine.EmbeddedScripts(typeof(DatabaseMigrationEngine).Assembly).OrderBy(script => script.Name, StringComparer.Ordinal)];

    private static async Task<Guid> OrderAsync(string database, string status)
    {
        var id = Guid.CreateVersion7();
        await MigratorTestSupport.ExecuteAsync(database, $"INSERT INTO orders (id, customer_id, status, owner_subject, tenant_id) SELECT '{id}', min(id), '{status}', 'owner', 'tenant' FROM customers");
        return id;
    }

    private static Task<bool> ValidatedAsync(string database) =>
        MigratorTestSupport.ScalarAsync<bool>(database, "SELECT convalidated FROM pg_constraint WHERE conname = 'ck_orders_status'");
}
