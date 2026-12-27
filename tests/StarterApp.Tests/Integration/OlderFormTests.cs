namespace StarterApp.Tests.Integration;

/// <summary>
/// A form saves only over the version it was filled in from, and the answer to a save says which version that made: the two places a form may take one from.
/// The record says who changed it last, for the form it was changed under.
/// </summary>
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class OlderFormTests(ApiTestFixture fixture) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => new(fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<CustomerReadModel> ReadAsync(int id) =>
        (await fixture.Client.GetFromJsonAsync<CustomerReadModel>($"/api/v1/customers/{id}"))!;

    private Task<HttpResponseMessage> CorrectAsync(int id, string name, string? seen) =>
        fixture.Client.PutAsJsonAsync($"/api/v1/customers/{id}", new UpdateCustomerCommand { Id = id, Name = name, Email = "riverbend@example.test", SeenVersion = seen });

    [Fact]
    public async Task ASaveSaysWhichVersionItMade_AndAFormFilledInBeforeIt_ChangesNothing()
    {
        using var created = await fixture.Client.PostAsJsonAsync("/api/v1/customers", new CreateCustomerCommand { Name = "Riverbend", Email = "riverbend@example.test" });
        var made = (await created.Content.ReadFromJsonAsync<CustomerDto>())!;
        var opened = await ReadAsync(made.Id);
        Assert.Equal(made.Version, opened.Version);

        using var first = await CorrectAsync(made.Id, "Riverbend Pty Ltd", opened.Version);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var now = await ReadAsync(made.Id);
        Assert.NotEqual(opened.Version, now.Version);
        Assert.Equal(now.Version, (await first.Content.ReadFromJsonAsync<CustomerDto>())!.Version);

        foreach (var stale in new[] { opened.Version, null })
        {
            using var second = await CorrectAsync(made.Id, "Riverbend Holdings", stale);
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        }

        using var nonsense = await CorrectAsync(made.Id, "Riverbend Holdings", "the last one");
        Assert.Equal(HttpStatusCode.BadRequest, nonsense.StatusCode);
        Assert.Equal("Riverbend Pty Ltd", (await ReadAsync(made.Id)).Name);
    }

    [Fact]
    public async Task TheRecordSaysThatYouChangedItLast_AndDoesNotWhenItCannotTell()
    {
        using var created = await fixture.Client.PostAsJsonAsync("/api/v1/customers", new CreateCustomerCommand { Name = "Riverbend", Email = "riverbend@example.test" });
        var id = (await created.Content.ReadFromJsonAsync<CustomerDto>())!.Id;
        var mine = await ReadAsync(id);
        Assert.True(mine.ChangedByMe);
        Assert.InRange(DateTimeOffset.UtcNow - mine.ChangedAt, TimeSpan.Zero, TimeSpan.FromMinutes(1));

        // One changed before the record said by whom.
        await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("UPDATE customers SET last_updated_by = NULL", connection);
            await command.ExecuteNonQueryAsync();
        }

        var page = await fixture.Client.GetFromJsonAsync<PagedResponse<CustomerReadModel>>("/api/v1/customers");
        Assert.False(Assert.Single(page!.Data).ChangedByMe);
    }
}
