using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.TestHost;

namespace StarterApp.Tests.Infrastructure;

// The sample binds no enum from the query, a header or deep in a body, so these routes stand in for a derived project's.
public sealed class EnumNamesMiddlewareTests : IAsyncLifetime
{
    private WebApplication? _app;
    private HttpClient? _client;

    public enum Shade
    {
        Light = 0,
        Dark = 1,
    }

    public sealed record Layer(Shade Shade);

    public sealed record Paint(Shade Shade, Shade? Trim, IReadOnlyList<Shade> Coats, Layer? Base);

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Services.AddProblemDetails();
        // The framework's converter as it ships, integers allowed, so every refusal here is the middleware's.
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        _app = builder.Build();
        _app.UseRouting();
        _app.UseMiddleware<EnumNamesMiddleware>();
        _app.MapGet("/query", (Shade shade, Shade? other) => Results.Ok(new { shade, other }));
        _app.MapGet("/list", ([FromQuery] Shade[] shades) => Results.Ok(shades));
        _app.MapGet("/route/{shade}", (Shade shade) => Results.Ok(shade));
        _app.MapGet("/header", ([FromHeader(Name = "X-Shade")] Shade shade) => Results.Ok(shade));
        _app.MapPost("/body", (Paint paint) => Results.Ok(paint));
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
            await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("/query?shade=1", null, "shade")]
    [InlineData("/query?shade=Light,Dark", null, "shade")]
    [InlineData("/query?shade=Light&other=1", null, "other")]
    [InlineData("/list?shades=Light&shades=1", null, "shades")]
    [InlineData("/list?shades=Light,Dark", null, "shades")]
    [InlineData("/route/1", null, "shade")]
    [InlineData("/route/Light,Dark", null, "shade")]
    [InlineData("/header", "1", "X-Shade")]
    [InlineData("/header", "Light,Dark", "X-Shade")]
    public async Task AnEnumBoundFromTheRequest_OtherThanOneOfItsNames_IsRefused(string path, string? header, string field)
    {
        var response = await GetAsync(path, header);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        Assert.Equal(["Give one of: Light, Dark."], problem!.Errors[field]);
    }

    [Theory]
    [InlineData("/query?shade=Dark", null)]
    [InlineData("/query?shade=Light&other=Dark", null)]
    [InlineData("/list?shades=Light&shades=Dark", null)]
    [InlineData("/route/Dark", null)]
    [InlineData("/header", "Light")]
    public async Task AnEnumBoundFromTheRequest_ByOneOfItsNames_IsRead(string path, string? header)
    {
        var response = await GetAsync(path, header);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("""{ "shade": 1, "coats": [] }""", "shade")]
    [InlineData("""{ "shade": "1", "coats": [] }""", "shade")]
    [InlineData("""{ "shade": "Light,Dark", "coats": [] }""", "shade")]
    [InlineData("""{ "shade": "Light", "trim": 0, "coats": [] }""", "trim")]
    [InlineData("""{ "shade": "Light", "coats": ["Dark", 1] }""", "coats[1]")]
    [InlineData("""{ "shade": "Light", "coats": [], "base": { "shade": "Light,Dark" } }""", "base.shade")]
    [InlineData("""{ "Shade": "Light", "Coats": [], "Base": { "Shade": 1 } }""", "Base.Shade")]
    public async Task AnEnumInABody_OtherThanOneOfItsNames_IsRefusedByWhereItIs(string body, string field)
    {
        var response = await _client!.PostAsync("/body", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        Assert.Equal(["Give one of: Light, Dark."], problem!.Errors[field]);
    }

    [Theory]
    [InlineData("""{ "shade": "Dark", "trim": null, "coats": ["light", "DARK"], "base": { "shade": "Light" } }""")]
    [InlineData("""{ "shade": "Dark", "coats": [] }""")]
    public async Task AnEnumInABody_ByOneOfItsNames_IsRead(string body)
    {
        var response = await _client!.PostAsync("/body", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // The binder takes the last of a repeated key, in whichever case, so every one of them is checked.
    [Theory]
    [InlineData("""{ "shade": "Light", "Shade": "Light,Dark", "coats": [] }""", "Shade")]
    [InlineData("""{ "Shade": 1, "shade": "Light", "coats": [] }""", "Shade")]
    [InlineData("""{ "shade": "Light", "shade": "Light,Dark", "coats": [] }""", "shade")]
    [InlineData("""{ "shade": "Light", "coats": [], "base": { "shade": "Light" }, "Base": { "shade": 1 } }""", "Base.shade")]
    public async Task ARepeatedKey_IsCheckedEachTime(string body, string field)
    {
        var response = await _client!.PostAsync("/body", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        Assert.Equal(["Give one of: Light, Dark."], problem!.Errors[field]);
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("iso-8859-1")]
    public async Task ABodyInAnotherEncoding_IsCheckedAsTheBinderReadsIt(string charset)
    {
        var encoding = Encoding.GetEncoding(charset);
        using var refused = await _client!.PostAsync("/body", new StringContent("""{ "shade": "Light,Dark", "coats": [] }""", encoding, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<HttpValidationProblemDetails>();
        Assert.Equal(["Give one of: Light, Dark."], problem!.Errors["shade"]);

        using var read = await _client!.PostAsync("/body", new StringContent("""{ "shade": "Dark", "coats": [] }""", encoding, "application/json"));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Theory]
    [InlineData("""{ "\ud800": 1, "shade": "Light", "coats": [] }""")]
    [InlineData("""{ "shade": "\ud800", "coats": [] }""")]
    public async Task TextThatIsNoText_IsLeftToTheFrameworksOwnRefusal(string body)
    {
        var response = await _client!.PostAsync("/body", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ABytePastUtf8_IsLeftToTheFrameworksOwnRefusal()
    {
        using var content = new ByteArrayContent([.. "{ \"coats\": [], \"shade\": \""u8, 0xFF, .. "\" }"u8]);
        content.Headers.ContentType = new("application/json");

        var response = await _client!.PostAsync("/body", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AMalformedBody_IsLeftToTheFrameworksOwnRefusal()
    {
        var response = await _client!.PostAsync("/body", new StringContent("""{ "shade": """, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string? header)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (header is not null)
            request.Headers.Add("X-Shade", header);
        return await _client!.SendAsync(request);
    }
}
