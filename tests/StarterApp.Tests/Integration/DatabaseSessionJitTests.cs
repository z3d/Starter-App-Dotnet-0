using Dapper;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class DatabaseSessionJitTests
{
    private readonly ApiTestFixture _fixture;

    public DatabaseSessionJitTests(ApiTestFixture fixture) => _fixture = fixture;

    public static TheoryData<string> Logins() => ["api", "worker"];

    [Fact]
    public async Task APlainSessionOnThisServer_HasJitOn_SoTheRuleIsSeenToChangeIt()
    {
        await using var connection = new NpgsqlConnection(_fixture.ApplicationConnectionString);
        await connection.OpenAsync();

        Assert.Equal("on", await ShowAsync(connection, "jit"));
    }

    [Fact]
    public async Task TheApiHostsDataSource_OpensEverySessionWithJitOff_ReopenedOrNew()
    {
        var dataSource = _fixture.Services.GetRequiredService<NpgsqlDataSource>();

        for (var round = 0; round < 3; round++)
        {
            await using var connection = await dataSource.OpenConnectionAsync();
            Assert.Equal("off", await ShowAsync(connection, "jit"));
        }

        var held = new List<NpgsqlConnection>();
        try
        {
            for (var count = 0; count < 3; count++)
                held.Add(await dataSource.OpenConnectionAsync());
            foreach (var connection in held)
                Assert.Equal("off", await ShowAsync(connection, "jit"));
        }
        finally
        {
            foreach (var connection in held)
                await connection.DisposeAsync();
        }
    }

    [Theory]
    [MemberData(nameof(Logins))]
    public async Task TheSharedDataSource_HasJitOff_OnANewSession_AndOnTheSameSessionTakenBackFromThePool(string login)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(ConnectionStringFor(login)) { MaxPoolSize = 1 }.ConnectionString;
        await using var dataSource = StarterApp.ServiceDefaults.DatabaseAuthentication.CreateDataSource(connectionString);

        int firstSession;
        await using (var first = await dataSource.OpenConnectionAsync())
        {
            firstSession = first.ProcessID;
            Assert.Equal("off", await ShowAsync(first, "jit"));
            await using var turnOn = new NpgsqlCommand("SET jit = on", first);
            await turnOn.ExecuteNonQueryAsync();
        }

        await using var reopened = await dataSource.OpenConnectionAsync();

        Assert.Equal(firstSession, reopened.ProcessID);
        Assert.Equal("off", await ShowAsync(reopened, "jit"));
    }

    [Theory]
    [MemberData(nameof(Logins))]
    public async Task OptionsAlreadyInTheConnectionString_StillApply_AlongsideJitOff(string login)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(ConnectionStringFor(login))
        {
            MaxPoolSize = 1,
            Options = "-c statement_timeout=43210 -c application_name=jit-rule-probe",
        }.ConnectionString;
        await using var dataSource = StarterApp.ServiceDefaults.DatabaseAuthentication.CreateDataSource(connectionString);

        for (var round = 0; round < 2; round++)
        {
            await using var connection = await dataSource.OpenConnectionAsync();
            Assert.Equal("off", await ShowAsync(connection, "jit"));
            Assert.Equal("43210ms", await ShowAsync(connection, "statement_timeout"));
            Assert.Equal("jit-rule-probe", await ShowAsync(connection, "application_name"));
        }
    }

    private string ConnectionStringFor(string login) =>
        login == "api" ? _fixture.ApplicationConnectionString : _fixture.WorkerConnectionString;

    private static Task<string?> ShowAsync(NpgsqlConnection connection, string setting) =>
        connection.ExecuteScalarAsync<string?>($"SHOW {setting}");
}
