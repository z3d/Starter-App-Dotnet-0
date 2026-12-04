using System.Text;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
public class WebAppHostingTests
{
    private readonly ApiTestFixture _fixture;

    public WebAppHostingTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/products/42")]
    [InlineData("/signed-out")]
    public async Task TheShell_IsServedForEveryClientRoute_NeverCached_UnderTheSitesPolicy(string path)
    {
        using var response = await _fixture.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(WebAppTestFiles.ShellMarker, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(StarterApp.Application.Infrastructure.WebApp.WebAppHosting.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Fact]
    public async Task AHashedAsset_IsCachedHard()
    {
        using var response = await _fixture.Client.GetAsync(WebAppTestFiles.AssetPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
        Assert.Equal(StarterApp.Application.Infrastructure.WebApp.WebAppHosting.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Theory]
    [InlineData("/api/v1/no-such-route")]
    [InlineData("/api")]
    [InlineData("/health/no-such-probe")]
    public async Task AServerPath_IsNeverTheShell(string path)
    {
        using var response = await _fixture.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(WebAppTestFiles.ShellMarker, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWriteToAClientRoute_IsNotTheShell()
    {
        using var response = await _fixture.Client.PostAsync("/products/42", new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.DoesNotContain(WebAppTestFiles.ShellMarker, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAnonymousCallToAnUnknownApiRoute_IsStillRefusedAsUnauthenticated_NotTold404()
    {
        using var client = _fixture.CreateClient();
        using var response = await client.PutAsync("/api/v1/no-such-route/1", new StringContent("{}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PageLoads_AreNotCaptured_WhileTheApiCallsBesideThemAre()
    {
        var page = $"page-{Guid.NewGuid():N}";
        var api = $"api-{Guid.NewGuid():N}";
        foreach (var path in new[] { "/", "/products/42", WebAppTestFiles.AssetPath })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Correlation-ID", page);
            using var response = await _fixture.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/products"))
        {
            request.Headers.Add("X-Correlation-ID", api);
            using var response = await _fixture.Client.SendAsync(request);
        }

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!_fixture.PayloadArchiveStore.Lines.Keys.Any(key => key.EndsWith($"/{api}.jsonl", StringComparison.Ordinal)) && DateTime.UtcNow < deadline)
            await Task.Delay(50);

        Assert.Contains(_fixture.PayloadArchiveStore.Lines.Keys, key => key.EndsWith($"/{api}.jsonl", StringComparison.Ordinal));
        Assert.DoesNotContain(_fixture.PayloadArchiveStore.Lines.Keys, key => key.Contains(page, StringComparison.Ordinal));
    }
}
