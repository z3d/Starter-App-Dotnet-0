using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class EnumNameTests
{
    private const string Names = "Pending, Confirmed, Processing, Shipped, Delivered, Cancelled";

    private readonly ApiTestFixture _fixture;

    public EnumNameTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("/api/v1/orders/status/1")]
    [InlineData("/api/v1/orders/status/99")]
    [InlineData("/api/v1/orders/status/Pending,Confirmed")]
    [InlineData("/api/v1/orders/status/%20Pending")]
    public async Task AnEnumInTheRoute_OtherThanOneOfItsNames_IsRefused(string path)
    {
        var response = await _fixture.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(Names, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/v1/orders/status/Pending")]
    [InlineData("/api/v1/orders/status/shipped")]
    public async Task AnEnumInTheRoute_ByOneOfItsNames_IsRead(string path)
    {
        var response = await _fixture.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("\"1\"")]
    [InlineData("\"Confirmed,Processing\"")]
    public async Task AnEnumInABody_OtherThanOneOfItsNames_IsRefused(string status)
    {
        var response = await PutStatusAsync(status);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        Assert.Equal([$"Give one of: {Names}."], problem!.Errors["status"]);
    }

    [Theory]
    [InlineData("\"Confirmed\"")]
    [InlineData("\"processing\"")]
    public async Task AnEnumInABody_ByOneOfItsNames_IsRead(string status)
    {
        var response = await PutStatusAsync(status);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task TheOpenApiDocument_StillNamesEachEnumsValues()
    {
        var document = await _fixture.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1").GetOpenApiDocumentAsync();
        using var stream = new MemoryStream();
        await document.SerializeAsJsonAsync(stream, OpenApiSpecVersion.OpenApi3_1);
        var schemas = JsonNode.Parse(stream.ToArray())!["components"]!["schemas"]!;

        Assert.Equal(
            new string?[] { "Pending", "Confirmed", "Processing", "Shipped", "Delivered", "Cancelled", null },
            schemas["OrderStatus"]!["enum"]!.AsArray().Select(value => value?.GetValue<string>()));
        Assert.Contains("\"$ref\":\"#/components/schemas/OrderStatus\"", schemas["UpdateOrderStatusCommand"]!["properties"]!["status"]!.ToJsonString(), StringComparison.Ordinal);
    }

    // An order that does not exist: a status the middleware lets through reaches the handler, which answers 404.
    private Task<HttpResponseMessage> PutStatusAsync(string status)
    {
        var id = Guid.CreateVersion7();
        var body = $$"""{ "orderId": "{{id}}", "status": {{status}} }""";
        return _fixture.Client.PutAsync($"/api/v1/orders/{id}/status", new StringContent(body, Encoding.UTF8, "application/json"));
    }
}
