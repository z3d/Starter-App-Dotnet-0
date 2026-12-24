using DbUp.Engine;
using static StarterApp.Tests.Integration.MigratorTestSupport;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public sealed class MigrationTimeoutLimitTests : IAsyncDisposable
{
    private readonly ScratchDatabases _databases;

    public MigrationTimeoutLimitTests(ApiTestFixture fixture)
    {
        _databases = new ScratchDatabases(fixture);
    }

    public ValueTask DisposeAsync() => _databases.DisposeAsync();

    [Theory]
    [InlineData("24.20:31:23.647", "00:10:00")]
    [InlineData("24.20:31:23.647", "24.20:31:23.647")]
    [InlineData("00:15:00", "24.20:31:23.647")]
    public async Task TheLongestAcceptedTimeouts_RunBothKindsOfScript(string statementTimeout, string noTransactionLockTimeout)
    {
        var database = _databases.Create();
        var options = Options(
            ("Migrator:LockTimeout", "24.20:31:23.647"),
            ("Migrator:StatementTimeout", statementTimeout),
            ("Migrator:NoTransactionLockTimeout", noTransactionLockTimeout));

        bool migrated;
        string log;
        using (var capture = new MigratorLogCapture())
        {
            migrated = DatabaseMigrationEngine.MigrateDatabase(database,
            [
                new SqlScript("0001_Expand_Notes.sql", "CREATE TABLE notes (id int, body text);"),
                new SqlScript("0002_Expand_NoteIndex.sql", DatabaseMigrationEngine.NoTransactionHeader + "\nCREATE INDEX CONCURRENTLY ix_notes_body ON notes (body);"),
                new SqlScript("0003_Expand_After.sql", "CREATE TABLE after_notes (id int);"),
            ], options);
            log = capture.Text;
        }

        Assert.True(migrated, log);
        Assert.Equal(["0001_Expand_Notes.sql", "0002_Expand_NoteIndex.sql", "0003_Expand_After.sql"], await JournalAsync(database));
    }
}
