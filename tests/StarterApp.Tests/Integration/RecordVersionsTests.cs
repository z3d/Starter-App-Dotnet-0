using Microsoft.EntityFrameworkCore.Infrastructure;

namespace StarterApp.Tests.Integration;

/// <summary>
/// A form saves only over the version it was filled in from, and a save answers with which record it took from which version to which. A page with another form
/// open on that record goes on only along such a chain, so "from" has to be what the save replaced, not what the page had read.
/// </summary>
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class RecordVersionsTests(ApiTestFixture fixture) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string? Moves(HttpResponseMessage response) =>
        response.Headers.TryGetValues(RecordVersions.Header, out var moves) ? Assert.Single(moves) : null;

    private async Task<CustomerReadModel> ReadAsync(int id) =>
        (await fixture.Client.GetFromJsonAsync<CustomerReadModel>($"/api/v1/customers/{id}"))!;

    private Task<HttpResponseMessage> CorrectAsync(int id, string name, string? seen) =>
        fixture.Client.PutAsJsonAsync($"/api/v1/customers/{id}", new UpdateCustomerCommand { Id = id, Name = name, Email = "riverbend@example.test", SeenVersion = seen });

    [Fact]
    public async Task ASaveSaysWhatItReplaced_AndAFormFilledInBeforeIt_ChangesNothing()
    {
        using var created = await fixture.Client.PostAsJsonAsync("/api/v1/customers", new CreateCustomerCommand { Name = "Riverbend", Email = "riverbend@example.test" });
        var made = (await created.Content.ReadFromJsonAsync<CustomerDto>())!;
        var opened = await ReadAsync(made.Id);
        Assert.Equal(made.Version, opened.Version);
        Assert.Equal($"{made.Id}::{opened.Version}", Moves(created));

        using var first = await CorrectAsync(made.Id, "Riverbend Pty Ltd", opened.Version);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        var now = await ReadAsync(made.Id);
        Assert.Equal($"{made.Id}:{opened.Version}:{now.Version}", Moves(first));

        foreach (var stale in new[] { opened.Version, null })
        {
            using var second = await CorrectAsync(made.Id, "Riverbend Holdings", stale);
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
            Assert.Null(Moves(second));
        }

        using var nonsense = await CorrectAsync(made.Id, "Riverbend Holdings", "the last one");
        Assert.Equal(HttpStatusCode.BadRequest, nonsense.StatusCode);
        Assert.Equal("Riverbend Pty Ltd", (await ReadAsync(made.Id)).Name);
    }

    // A context without the interceptor saves a record and says nothing of its version, and every other form open on that record is then refused.
    [Fact]
    public void EveryContextWithAVersionedRecord_SaysWhatItsSavesDidToTheVersion()
    {
        using var scope = fixture.Services.CreateScope();
        var contexts = typeof(IApplicationMarker).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(DbContext)) && !type.IsAbstract).Select(scope.ServiceProvider.GetService).OfType<DbContext>()
            .Where(context => context.Model.GetEntityTypes().Any(entity => entity.FindProperty("RowVersion") is not null)).ToList();
        Assert.NotEmpty(contexts);

        var silent = contexts.Where(context => context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.Interceptors?.Any(interceptor => interceptor is RecordVersionsInterceptor) != true)
            .Select(context => context.GetType().Name).ToList();
        Assert.True(silent.Count == 0, "Add RecordVersionsInterceptor beside DomainEventsInterceptor: " + string.Join(", ", silent));
    }
}
