namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class DbUpApiTests : IAsyncLifetime
{
    private readonly ApiTestFixture _fixture;
    private readonly ITestOutputHelper _output;

    public DbUpApiTests(ApiTestFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    public async ValueTask InitializeAsync()
    {
        // Reset database before each test
        try
        {
            _output.WriteLine("Resetting database for DbUp test");
            await _fixture.ResetDatabaseAsync();
            _output.WriteLine("Database reset complete for DbUp test");
        }
        catch (Exception ex)
        {
            _output.WriteLine($"Error during database reset for DbUp test: {ex.GetType().Name}");
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        // The catalog tests read every table in this shared database, so the journal these tests make must not outlive them.
        await using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("DROP TABLE IF EXISTS public.custom_schema_versions, public.test_table", connection);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task ShouldUseDbUpToInsertData_ThenQueryViaApi()
    {
        // Arrange - the caller's tenant settings, written straight to the table by a DbUp script
        var insertScript = $@"
            INSERT INTO tenant_settings (tenant_id, palette, updated_by)
            VALUES ('{TestJwtIdentity.DefaultTenantId}', 'forest', '{TestJwtIdentity.DefaultSubject}');
        ";

        var upgradeEngine = DeployChanges.To
            .PostgresqlDatabase(_fixture.ConnectionString)
            .WithScript("InsertTestSettings", insertScript)
            .JournalToPostgresqlTable("public", "custom_schema_versions")
            .WithTransaction()
            .Build();

        var result = upgradeEngine.PerformUpgrade();
        Assert.True(result.Successful, $"DbUp script execution failed: {result.Error}");

        // Act - read them through the API
        var settings = await _fixture.Client.GetFromJsonAsync<TenantSettingsReadModel>("/api/v1/settings/appearance");

        // Assert
        Assert.NotNull(settings);
        Assert.Equal("forest", settings.Palette);
        Assert.Equal(TestJwtIdentity.DefaultSubject, settings.UpdatedBy);
    }

    [Fact]
    public async Task ShouldWriteViaApi_ThenVerifyWithPostgresQuery()
    {
        var response = await _fixture.Client.PutAsJsonAsync("/api/v1/settings/appearance", new UpdateTenantSettingsCommand { Palette = "coral" });
        response.EnsureSuccessStatusCode();

        using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        using var command = new NpgsqlCommand("SELECT COUNT(*) FROM tenant_settings WHERE tenant_id = @TenantId AND palette = @Palette", connection);
        command.Parameters.AddWithValue("@TenantId", TestJwtIdentity.DefaultTenantId);
        command.Parameters.AddWithValue("@Palette", "coral");

        var count = Convert.ToInt32(await command.ExecuteScalarAsync());

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task ShouldRunCustomDbUpScript_ThenCleanUp()
    {
        // Step 1: Create test table using DbUp
        var createTableScript = @"
            CREATE TABLE test_table (
                id integer CONSTRAINT pk_test_table PRIMARY KEY,
                name varchar(100) NOT NULL,
                created_at timestamptz NOT NULL CONSTRAINT df_test_table_created_at DEFAULT now()
            )
        ";

        var insertDataScript = @"
            INSERT INTO test_table (id, name) VALUES (1, 'Test Item 1');
            INSERT INTO test_table (id, name) VALUES (2, 'Test Item 2');
            INSERT INTO test_table (id, name) VALUES (3, 'Test Item 3');
        ";

        // Run script with DbUp and use a custom journal table to avoid conflicts
        var upgradeEngine = DeployChanges.To
            .PostgresqlDatabase(_fixture.ConnectionString)
            .WithScript("CreateTestTable", createTableScript)
            .WithScript("InsertTestData", insertDataScript)
            .JournalToPostgresqlTable("public", "custom_schema_versions")
            .WithTransaction()
            .Build();

        var dbUpResult = upgradeEngine.PerformUpgrade();
        Assert.True(dbUpResult.Successful, $"DbUp script execution failed: {dbUpResult.Error}");

        // Step 2: Verify table and data exists using parameterized query
        using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();

        using var command = new NpgsqlCommand("SELECT COUNT(*) FROM test_table", connection);
        var queryResult = await command.ExecuteScalarAsync();
        var count = queryResult != null ? Convert.ToInt32(queryResult) : 0;

        Assert.Equal(3, count);

        // Step 3: Clean up (drop the test table)
        var dropTableScript = "DROP TABLE test_table";

        var cleanupEngine = DeployChanges.To
            .PostgresqlDatabase(_fixture.ConnectionString)
            .WithScript("DropTestTable", dropTableScript)
            .JournalToPostgresqlTable("public", "custom_schema_versions")
            .WithTransaction()
            .Build();

        var cleanupResult = cleanupEngine.PerformUpgrade();
        Assert.True(cleanupResult.Successful, $"DbUp cleanup script execution failed: {cleanupResult.Error}");

        // Step 4: Verify table was dropped using parameterized query
        using var connection2 = new NpgsqlConnection(_fixture.ConnectionString);
        await connection2.OpenAsync();

        using var command2 = new NpgsqlCommand(
            "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @TableName",
            connection2);

        command2.Parameters.AddWithValue("@TableName", "test_table");

        var dropQueryResult = await command2.ExecuteScalarAsync();
        var tableExists = dropQueryResult != null ? Convert.ToInt32(dropQueryResult) : 0;

        Assert.Equal(0, tableExists);
    }
}
