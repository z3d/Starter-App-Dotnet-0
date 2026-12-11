namespace StarterApp.Tests.Application.Commands;

public abstract class PostgresCommandHandlerTestBase : IAsyncLifetime
{
    private readonly ApiTestFixture _fixture;

    protected PostgresCommandHandlerTestBase(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async ValueTask InitializeAsync()
    {
        await _fixture.ResetDatabaseAsync();
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    protected ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_fixture.ConnectionString)
            .AddInterceptors(new DomainEventsInterceptor(TimeProvider.System))
            .Options;

        return new ApplicationDbContext(options);
    }
}
