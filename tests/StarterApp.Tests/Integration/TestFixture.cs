using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Respawn;
using Respawn.Graph;
using StarterApp.ServiceDefaults.Payloads;
using Testcontainers.PostgreSql;

namespace StarterApp.Tests.Integration;

public class TestDatabaseFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgresContainer;
    public string ConnectionString { get; private set; } = null!;

    // The logins the API and the worker sign in as, made by the migrator's role setup as when deployed.
    public const string ApplicationLogin = "starterapp_api";
    public const string WorkerLogin = "starterapp_functions";
    private const string ApplicationPassword = "application-test-password";
    private const string WorkerPassword = "worker-test-password";

    public string ApplicationConnectionString => LoginConnectionString(ApplicationLogin, ApplicationPassword);

    public string WorkerConnectionString => LoginConnectionString(WorkerLogin, WorkerPassword);

    // What a managed server gives its administrator: no superuser, CREATEDB and CREATEROLE, and membership of the provider's administrator group, which owns the database.
    public const string MigratorLogin = "starterapp_admin";
    private const string MigratorPassword = "migrator-test-password";
    private const string AdministratorGroup = "managed_server_admins";

    public string MigratorConnectionString => LoginConnectionString(MigratorLogin, MigratorPassword);

    private string LoginConnectionString(string login, string password) =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { Username = login, Password = password }.ConnectionString;
    private Respawner _respawner = null!;
    private const string DbName = "starterapp_tests";
    private const string DbUsername = "postgres";
    private const string DbPassword = "postgres";

    public TestDatabaseFixture()
    {
        _postgresContainer = new PostgreSqlBuilder("postgres:16-alpine")
            .WithDatabase(DbName)
            .WithUsername(DbUsername)
            .WithPassword(DbPassword)
            .Build();
    }

    public async ValueTask InitializeAsync()
    {
        try
        {
            Console.WriteLine("Starting PostgreSQL container...");
            await _postgresContainer.StartAsync();
            ConnectionString = _postgresContainer.GetConnectionString();
            Console.WriteLine($"Using connection string: {ConnectionString}");

            await CreateMigratorLoginAsync();

            // Run DbUp migrations on the test database
            Console.WriteLine("Applying database migrations using DbUp...");
            if (!RunDbUpMigrations(MigratorConnectionString))
            {
                throw new InvalidOperationException("Failed to apply database migrations");
            }
            Console.WriteLine("Database migrations applied successfully");

            await StarterApp.DbMigrator.ApplicationRoleSetup.ApplyAsync(MigratorConnectionString,
            [
                new StarterApp.DbMigrator.ApplicationLogin(StarterApp.DbMigrator.ApplicationRoleSetup.ApplicationRole, ApplicationLogin, ApplicationPassword, null),
                new StarterApp.DbMigrator.ApplicationLogin(StarterApp.DbMigrator.ApplicationRoleSetup.WorkerRole, WorkerLogin, WorkerPassword, null),
            ]);

            // Initialize Respawner for cleaning database between tests
            await InitializeRespawner();
            Console.WriteLine("Respawner initialized successfully");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error initializing test database: {ex}");
            throw;
        }
    }

    private async Task CreateMigratorLoginAsync()
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"""
            CREATE ROLE {AdministratorGroup} NOLOGIN NOSUPERUSER NOBYPASSRLS;
            CREATE ROLE {MigratorLogin} LOGIN PASSWORD '{MigratorPassword}' NOSUPERUSER NOBYPASSRLS CREATEDB CREATEROLE IN ROLE {AdministratorGroup};
            ALTER DATABASE {DbName} OWNER TO {AdministratorGroup};
            """, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static bool RunDbUpMigrations(string connectionString)
    {
        try
        {
            // The migrator's own path: its per-script transactions and its no-transaction scripts, as when deployed.
            return StarterApp.DbMigrator.DatabaseMigrationEngine.MigrateDatabase(connectionString, Assembly.Load("StarterApp.DbMigrator"));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Migration exception: {ex}");
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        IReadOnlyList<string> leftBehind = [];
        try
        {
            if (ConnectionString is not null)
                leftBehind = await ScratchDatabases.LeftBehindAsync(ConnectionString);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
        {
            Console.WriteLine($"Could not look for scratch databases: {ex.Message}");
        }

        try
        {
            await _postgresContainer.DisposeAsync();
            Console.WriteLine("PostgreSQL container disposed");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error disposing PostgreSQL container: {ex}");
        }

        if (leftBehind.Count > 0)
        {
            var message = $"The run left {leftBehind.Count} scratch database(s) on the server: {string.Join(", ", leftBehind)}. A test that needs its own database takes it from {nameof(ScratchDatabases)}, which drops it.";
            // The runner shows a cleanup failure by its kind alone at normal verbosity.
            await Console.Error.WriteLineAsync(message);
            throw new InvalidOperationException(message);
        }
    }

    private async Task InitializeRespawner()
    {
        try
        {
            using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
            {
                DbAdapter = DbAdapter.Postgres,
                SchemasToInclude = Conventions.ModuleRegistry.Modules.Select(module => module.Schema).Prepend("public").ToArray(),
                TablesToIgnore = new Table[] { new Table("schemaversions") }
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error initializing Respawner: {ex}");
            throw;
        }
    }

    // A host can write a row after its response has gone (a queued log or archive write), so a row from the test before can arrive while
    // the reset truncates its table, and PostgreSQL ends the deadlock by failing the reset. A failed truncate changes nothing, so the
    // reset is run again; the late row has landed by then and is truncated with the rest.
    private async Task ResetOutlastingALateWriteAsync(NpgsqlConnection connection)
    {
        const int attempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await _respawner.ResetAsync(connection);
                return;
            }
            catch (PostgresException deadlock) when (deadlock.SqlState == PostgresErrorCodes.DeadlockDetected && attempt < attempts)
            {
                Console.WriteLine($"The reset lost a deadlock to a late write (attempt {attempt}); resetting again");
                await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt));
            }
        }
    }

    public async Task ResetDatabaseAsync()
    {
        try
        {
            Console.WriteLine("Resetting database for test");
            using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();

            // DbUp manages its schema journal, and Respawn leaves it alone between tests.
            // Replica mode skips the triggers that make a table append-only; only a superuser may set it.
            await using (var replica = new NpgsqlCommand("SET session_replication_role = replica", connection))
                await replica.ExecuteNonQueryAsync();
            try
            {
                await ResetOutlastingALateWriteAsync(connection);
            }
            finally
            {
                await using var restore = new NpgsqlCommand("RESET session_replication_role", connection);
                await restore.ExecuteNonQueryAsync();
            }

            Console.WriteLine("Database reset complete");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error resetting database: {ex}");
            throw;
        }
    }
}

// Make ApiTestFixture have a parameterless constructor for xUnit and proper connection string sharing
public class ApiTestFixture : WebApplicationFactory<IApiMarker>, IAsyncLifetime
{
    private readonly TestDatabaseFixture _dbFixture;
    private readonly Serilog.ILogger _logger;
    private int _disposed;
    public InMemoryPayloadArchiveStore PayloadArchiveStore { get; } = new();
    public HttpClient Client { get; private set; } = null!;

    // Set here so a BUILD variable on the machine running the tests is never what readiness names.
    public const string Build = "build-under-test";

    // The superuser's: setup and checks that see every tenant, and the reset between tests. Nothing is migrated on it.
    public string ConnectionString => _dbFixture.ConnectionString;

    public string ApplicationConnectionString => _dbFixture.ApplicationConnectionString;

    public string WorkerConnectionString => _dbFixture.WorkerConnectionString;

    // The login the migration scripts and the role set-up ran as.
    public string MigratorConnectionString => _dbFixture.MigratorConnectionString;

    // Parameterless constructor for xUnit collection fixture
    public ApiTestFixture()
    {
        _logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console()
            .CreateLogger();

        _dbFixture = new TestDatabaseFixture();
    }
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The connection string is set as an environment variable in InitializeAsync
        // before this method is called, so Program.cs should find it successfully

        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(TestJwtIdentity.Configuration);
            // Every test calls as one subject, so the per-subject limit would queue the suite a window at a time.
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["RateLimiting:PermitLimit"] = "1000000" });
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["BUILD"] = Build });
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { [StarterApp.Application.Infrastructure.WebApp.WebAppHosting.RootSettingName] = WebAppTestFiles.Root });
        });

        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddSerilog(_logger);
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPayloadArchiveStore>();
            services.AddSingleton<IPayloadArchiveStore>(PayloadArchiveStore);
            TestJwtIdentity.ConfigureTestJwtValidation(services);
        });
    }
    public async ValueTask InitializeAsync()
    {
        try
        {
            // Initialize the database fixture first to get the connection string
            Log.Information("Initializing database fixture");
            await _dbFixture.InitializeAsync();

            // Set the connection string as environment variable before creating the client
            // This ensures Program.cs can find it during WebApplicationFactory host creation
            Environment.SetEnvironmentVariable("ConnectionStrings__database", _dbFixture.ApplicationConnectionString);

            // Then create the client with the configured web host
            ClientOptions.AllowAutoRedirect = false;
            Client = CreateDefaultClient(new JwtSigningHandler());
            Log.Information("Test API client created and ready");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error initializing ApiTestFixture");
            throw;
        }
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        Environment.SetEnvironmentVariable("ConnectionStrings__database", null);
        try
        {
            Client?.Dispose();
            await base.DisposeAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error disposing the API hosts");
        }

        await _dbFixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    public async Task ResetDatabaseAsync()
    {
        try
        {
            await _dbFixture.ResetDatabaseAsync();
            PayloadArchiveStore.Clear();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error resetting database in ApiTestFixture");
            throw;
        }
    }

    public HttpClient CreateUnauthenticatedClient()
    {
        return CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }
}

// Fix the test collection definition
[CollectionDefinition("Integration Tests")]
public class IntegrationTestCollection : ICollectionFixture<ApiTestFixture>
{
    // This class has no code, and is never created. Its purpose is to be the place
    // to apply [CollectionDefinition] and all the ICollectionFixture<> interfaces.
}
