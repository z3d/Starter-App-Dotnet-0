using Dapper;
using DbUp.Engine;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed class MigratorLoginTests : IAsyncDisposable
{
    private const string PlainScript = "0001_Expand_Plain.sql";
    private const string StoringScript = "0002_Expand_StoredSetting.sql";

    private readonly ApiTestFixture _fixture;
    private readonly ScratchDatabases _databases;

    public MigratorLoginTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _databases = new ScratchDatabases(fixture);
    }

    public ValueTask DisposeAsync() => _databases.DisposeAsync();

    [Fact]
    public async Task TheMigratorLogin_IsWhatAManagedServersAdministratorIs_NotASuperuser()
    {
        await using var connection = await OpenAsync(_fixture.MigratorConnectionString);
        await using var command = new NpgsqlCommand("""
            SELECT login.rolsuper, login.rolbypassrls, login.rolcreatedb, login.rolcreaterole,
                   acting.rolsuper, acting.rolbypassrls,
                   pg_has_role(current_user, d.datdba, 'MEMBER'), owner.rolsuper
            FROM pg_database d
            JOIN pg_roles owner ON owner.oid = d.datdba
            CROSS JOIN pg_roles login
            CROSS JOIN pg_roles acting
            WHERE d.datname = current_database() AND login.rolname = session_user AND acting.rolname = current_user
            """, connection);
        var rows = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                rows.Add($"login super={reader.GetBoolean(0)} bypass={reader.GetBoolean(1)} createdb={reader.GetBoolean(2)} createrole={reader.GetBoolean(3)}; " +
                    $"acting as super={reader.GetBoolean(4)} bypass={reader.GetBoolean(5)}; " +
                    $"database owned by it or a role it is in={reader.GetBoolean(6)}, by a superuser={reader.GetBoolean(7)}");
        }

        Assert.Equal(
            ["login super=False bypass=False createdb=True createrole=True; acting as super=False bypass=False; database owned by it or a role it is in=True, by a superuser=False"],
            rows);
    }

    [Fact]
    public async Task TheMigratorLogin_HoldsNoPredefinedRole_AndNobodyHoldsAPrivilegeOnAParameter()
    {
        await using var connection = await OpenAsync(_fixture.MigratorConnectionString);

        var predefined = (await connection.QueryAsync<string>("""
            SELECT r.rolname::text FROM pg_roles r
            WHERE r.rolname LIKE 'pg\_%' AND r.rolname <> 'pg_database_owner' AND pg_has_role(session_user, r.oid, 'MEMBER')
            ORDER BY 1
            """)).ToList();
        var parameters = (await connection.QueryAsync<string>("SELECT parname::text FROM pg_parameter_acl ORDER BY 1")).ToList();

        Assert.Empty(predefined);
        Assert.Empty(parameters);
    }

    [Theory]
    [InlineData("function")]
    [InlineData("role")]
    [InlineData("database")]
    public async Task AScriptThatStoresACustomSetting_IsRefusedForThePermissionOnTheParameter_AndLeavesNothingBehind(string storedOn)
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var database = _databases.Create();
        var databaseName = new NpgsqlConnectionStringBuilder(database).Database;
        var setting = "app.scratch_" + suffix;
        var role = "scratch_role_" + suffix;
        var storing = storedOn switch
        {
            "function" => $"CREATE FUNCTION scratch_function() RETURNS int LANGUAGE sql SET {setting} = 'on' AS 'SELECT 1';",
            "role" => $"CREATE ROLE {role}; ALTER ROLE {role} SET {setting} = 'on';",
            "database" => $"ALTER DATABASE {databaseName} SET {setting} = 'on';",
            _ => throw new ArgumentOutOfRangeException(nameof(storedOn), storedOn, "No script stores a setting there."),
        };

        try
        {
            var migrated = DatabaseMigrationEngine.MigrateDatabase(database,
            [
                new SqlScript(PlainScript, "CREATE TABLE plain_table (id int);"),
                new SqlScript(StoringScript, storing),
            ]);

            await using var scratch = await OpenAsync(database);
            Assert.False(migrated, $"The migrator login stored {setting} on a {storedOn}, which only a superuser or a holder of SET on the parameter may do.");
            Assert.Equal([PlainScript], (await scratch.QueryAsync<string>("SELECT scriptname FROM schemaversions ORDER BY scriptname")).ToList());
            Assert.Equal(0L, await scratch.ExecuteScalarAsync<long>("""
                SELECT (SELECT count(*) FROM pg_proc p, unnest(p.proconfig) AS stored WHERE starts_with(stored, @prefix))
                     + (SELECT count(*) FROM pg_db_role_setting s, unnest(s.setconfig) AS stored WHERE starts_with(stored, @prefix))
                """, new { prefix = setting + "=" }));
            Assert.True(await scratch.ExecuteScalarAsync<bool>(
                "SELECT to_regproc('scratch_function') IS NULL AND NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = @role)", new { role }));

            await using var transaction = await scratch.BeginTransactionAsync();
            var refused = await Assert.ThrowsAsync<PostgresException>(() => scratch.ExecuteAsync(storing, transaction: transaction));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
            Assert.Contains("permission denied to set parameter", refused.MessageText, StringComparison.Ordinal);
        }
        finally
        {
            await using var superuser = await OpenAsync(_fixture.ConnectionString);
            await superuser.ExecuteAsync($"DROP ROLE IF EXISTS {role}");
        }
    }

    [Fact]
    public async Task TheMigratorLogin_WithNoTenantBound_CannotWriteATenantTableItOwns_WhoseRowSecurityIsForced()
    {
        await using var connection = await OpenAsync(_fixture.MigratorConnectionString);
        Assert.True(await connection.ExecuteScalarAsync<bool>("""
            SELECT c.relrowsecurity AND c.relforcerowsecurity AND pg_has_role(current_user, c.relowner, 'MEMBER')
            FROM pg_class c WHERE c.oid = 'public.tenant_settings'::regclass
            """), "tenant_settings should have forced row-level security and be owned by the migrator login or a role it is in.");

        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync("SELECT set_config('app.tenant_id', '', true)", transaction: transaction);

        var planted = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(
            "INSERT INTO tenant_settings (tenant_id, palette, updated_by) VALUES ('migrator-planted-tenant', 'sky', 'someone')", transaction: transaction));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, planted.SqlState);
        Assert.Contains("row-level security policy", planted.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSharedDatabasesJournal_ListsEveryEmbeddedMigratorScript()
    {
        var embedded = DatabaseMigrationEngine.EmbeddedScripts(typeof(DatabaseMigrationEngine).Assembly).Select(script => script.Name).ToList();
        Assert.NotEmpty(embedded);

        await using var connection = await OpenAsync(_fixture.MigratorConnectionString);
        var journal = (await connection.QueryAsync<string>("SELECT scriptname FROM schemaversions")).ToList();

        Assert.Empty(embedded.Except(journal, StringComparer.Ordinal));
    }

    [Fact]
    public async Task TheJournalAndEveryForcedTable_AreOwnedByTheMigratorLoginOrARoleItIsIn_NeverASuperuser()
    {
        await using var connection = await OpenAsync(_fixture.MigratorConnectionString);
        var tables = (await connection.QueryAsync<(string Name, string Owner, bool OwnerIsSuperuser, bool Held)>("""
            SELECT n.nspname || '.' || c.relname, owner.rolname, owner.rolsuper, pg_has_role(current_user, c.relowner, 'MEMBER')
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_roles owner ON owner.oid = c.relowner
            WHERE c.relkind IN ('r', 'p') AND (c.relforcerowsecurity OR (n.nspname = 'public' AND c.relname = 'schemaversions'))
            ORDER BY 1
            """)).ToList();

        Assert.Contains(tables, table => table.Name == "public.schemaversions");
        Assert.Contains(tables, table => table.Name == "public.tenant_settings");
        var failures = tables.Where(table => table.OwnerIsSuperuser || !table.Held)
            .Select(table => $"{table.Name} is owned by {table.Owner} (superuser={table.OwnerIsSuperuser}, held by the migrator login={table.Held})")
            .ToList();
        Assert.True(failures.Count == 0, "The migrations made these tables, so their owner is who the migrations ran as:\n" + string.Join("\n", failures));
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }
}
