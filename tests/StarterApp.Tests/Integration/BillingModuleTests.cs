using Dapper;
using StarterApp.Tests.SyntheticModules.Modules.Billing;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Application;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Contracts;
using StarterApp.Tests.SyntheticModules.Modules.Billing.Data;
using static StarterApp.Tests.Conventions.TenantRowSecurityRules;

namespace StarterApp.Tests.Integration;

// The pinned module run as a first module runs: its script on a migrated database of its own, then the migrator's role setup, then its handler and read as the API's login.
// Its own database, so a derived project whose first module is also called Billing keeps its schema in the shared one.
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class BillingModuleTests : IAsyncLifetime
{
    private const string TenantA = "billing-tenant-a";
    private const string TenantB = "billing-tenant-b";

    internal static readonly string MigrationScript =
        Path.Combine("tests", "StarterApp.Tests", "SyntheticModules", "Scripts", "Expand_CreateBillingSchema.sql");

    private const string Database = "pinned_module_exemplar";
    private static readonly SemaphoreSlim Migrating = new(1, 1);
    private static bool _migrated;

    private readonly ApiTestFixture _fixture;
    private ServiceProvider _services = null!;

    public BillingModuleTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    private string AdminConnectionString => new NpgsqlConnectionStringBuilder(_fixture.ConnectionString) { Database = Database }.ConnectionString;

    // The module's script, the platform's scripts and the role set-up run as the migrator's login, as when deployed; the superuser only seeds and checks.
    private string MigratorConnectionString => new NpgsqlConnectionStringBuilder(_fixture.MigratorConnectionString) { Database = Database }.ConnectionString;

    private string ApiConnectionString => new NpgsqlConnectionStringBuilder(_fixture.ApplicationConnectionString) { Database = Database }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await MigrateOwnDatabaseAsync();
        await DropSchemaAsync();

        await using (var migrator = await OpenAsync(MigratorConnectionString))
        await using (var transaction = await migrator.BeginTransactionAsync())
        {
            await migrator.ExecuteAsync("TRUNCATE public.outbox_messages", transaction: transaction);
            await migrator.ExecuteAsync(await File.ReadAllTextAsync(Path.Combine(TestPaths.RepoRoot, MigrationScript)), transaction: transaction);
            await transaction.CommitAsync();
        }

        await ApplicationRoleSetup.ApplyAsync(MigratorConnectionString, []);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<CurrentUserAccessor>();
        services.AddScoped<ICurrentUser>(provider => provider.GetRequiredService<CurrentUserAccessor>());
        services.AddPersistence(ApiConnectionString);
        services.AddBillingModule();
        services.AddScoped<IssueInvoiceCommandHandler>();
        _services = services.BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await DropSchemaAsync();
    }

    [Fact]
    public async Task IssuingAnInvoice_WritesItInTheBillingSchema_AndItsEventInTheSharedOutbox()
    {
        var issued = await IssueAsync(TenantA, 120.50m);

        await using var admin = await OpenAsync(AdminConnectionString);
        var row = await admin.QuerySingleAsync<(string TenantId, decimal Amount, string Currency)>(
            "SELECT tenant_id, amount, currency FROM billing.invoices WHERE id = @Id", new { Id = issued.InvoiceId });
        Assert.Equal((TenantA, 120.50m, "AUD"), row);

        var events = (await admin.QueryAsync<string>(
            "SELECT payload FROM public.outbox_messages WHERE type = @Type", new { Type = InvoiceIssuedDomainEvent.Contract })).ToList();
        var payload = Assert.Single(events);
        Assert.Contains(issued.InvoiceId.ToString(), payload, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(TenantA, payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherTenant_CannotReadTheInvoice_ThroughTheContractOrTheDbContext()
    {
        var issued = await IssueAsync(TenantA, 75m);

        Assert.Equal(issued, await ReadAsync(TenantA, issued.InvoiceId));
        Assert.Null(await ReadAsync(TenantB, issued.InvoiceId));

        using var scope = ScopeFor(TenantB);
        var context = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        Assert.Empty(await context.Invoices.ToListAsync());
    }

    [Fact]
    public async Task ASaveThatFailsAtCommit_LeavesNeitherTheInvoiceNorItsEvent()
    {
        await using (var admin = await OpenAsync(AdminConnectionString))
        {
            await admin.ExecuteAsync("""
                CREATE FUNCTION billing.refuse_at_commit() RETURNS trigger LANGUAGE plpgsql AS
                $$ BEGIN RAISE EXCEPTION 'refused at commit'; END $$;
                CREATE CONSTRAINT TRIGGER refuse_at_commit AFTER INSERT ON billing.invoices
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION billing.refuse_at_commit();
                """);
        }

        var refused = await Assert.ThrowsAnyAsync<Exception>(() => IssueAsync(TenantA, 13.13m));
        Assert.Contains("refused at commit", refused.ToString(), StringComparison.Ordinal);

        await using var check = await OpenAsync(AdminConnectionString);
        Assert.Equal(0L, await check.ExecuteScalarAsync<long>("SELECT count(*) FROM billing.invoices"));
        Assert.Equal(0L, await check.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM public.outbox_messages WHERE type = @Type", new { Type = InvoiceIssuedDomainEvent.Contract }));
    }

    [Fact]
    public async Task TheModulesTable_PassesTheTenantCatalogRules_AndTheRoleSetupGrantsIt()
    {
        await using var admin = await OpenAsync(AdminConnectionString);
        var (tables, policies) = await TenantRowSecurityTests.ReadCatalogAsync(admin, null);

        Assert.Contains(tables, table => table.Name == "billing.invoices" && table.HasTenantId && table.RowSecurity && table.ForceRowSecurity);
        Assert.Empty(Violations(tables, policies, PlatformTables, CrossTenantPolicies));
        Assert.Empty(await TenantRowSecurityTests.UnusableTablesAsync(admin, null));
    }

    private async Task<InvoiceSummary> IssueAsync(string tenantId, decimal amount)
    {
        using var scope = ScopeFor(tenantId);
        return await scope.ServiceProvider.GetRequiredService<IssueInvoiceCommandHandler>()
            .HandleAsync(new IssueInvoiceCommand(amount, "AUD"), CancellationToken.None);
    }

    private async Task<InvoiceSummary?> ReadAsync(string tenantId, Guid invoiceId)
    {
        using var scope = ScopeFor(tenantId);
        return await scope.ServiceProvider.GetRequiredService<IInvoiceReads>().GetByIdAsync(invoiceId, CancellationToken.None);
    }

    private IServiceScope ScopeFor(string tenantId)
    {
        var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<CurrentUserAccessor>()
            .Set(new CurrentUser("billing-subject", AuthenticatedPrincipalType.User, tenantId, []));
        return scope;
    }

    private async Task DropSchemaAsync()
    {
        await using var migrator = await OpenAsync(MigratorConnectionString);
        await migrator.ExecuteAsync("DROP SCHEMA IF EXISTS billing CASCADE");
    }

    private async Task MigrateOwnDatabaseAsync()
    {
        await Migrating.WaitAsync();
        try
        {
            if (_migrated)
                return;

            await using (var server = await OpenAsync(_fixture.MigratorConnectionString))
            {
                await server.ExecuteAsync($"DROP DATABASE IF EXISTS {Database} WITH (FORCE)");
                await server.ExecuteAsync($"CREATE DATABASE {Database}");
            }

            Assert.True(DatabaseMigrationEngine.MigrateDatabase(MigratorConnectionString, typeof(DatabaseMigrationEngine).Assembly));
            _migrated = true;
        }
        finally
        {
            Migrating.Release();
        }
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }
}
