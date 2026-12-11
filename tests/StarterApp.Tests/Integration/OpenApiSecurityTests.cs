using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class OpenApiSecurityTests
{
    private readonly ApiTestFixture _fixture;

    public OpenApiSecurityTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("/health/liveness", "get")]
    [InlineData("/api/v1/client-events", "post")]
    public async Task AnAnonymousRoute_DeclaresAnEmptySecurityRequirement(string path, string verb)
    {
        var document = await DocumentAsync();

        var security = document["paths"]![path]![verb]!["security"];

        Assert.NotNull(security);
        Assert.Empty(security.AsArray());
    }

    [Theory]
    [InlineData("/api/v1/settings/appearance", "get")]
    [InlineData("/api/v1/assistant", "get")]
    public async Task AnAuthorizedRoute_StillRequiresTheBearerToken(string path, string verb)
    {
        var document = await DocumentAsync();

        var security = document["paths"]![path]![verb]!["security"] ?? document["security"];

        var requirement = Assert.Single(security!.AsArray());
        Assert.True(requirement!.AsObject().ContainsKey("Bearer"));
    }

    private async Task<JsonNode> DocumentAsync()
    {
        var document = await _fixture.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1").GetOpenApiDocumentAsync();
        using var stream = new MemoryStream();
        await document.SerializeAsJsonAsync(stream, OpenApiSpecVersion.OpenApi3_1);
        return JsonNode.Parse(stream.ToArray())!;
    }
}
