namespace StarterApp.Tests.Infrastructure;

public class WebAppHostingRulesTests
{
    private static HttpContext Request(string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        return context;
    }

    [Theory]
    [InlineData("GET", "/", true)]
    [InlineData("HEAD", "/products/42", true)]
    [InlineData("GET", "/assets/app.js", true)]
    [InlineData("GET", "/apiary", true)]
    [InlineData("POST", "/products/42", false)]
    [InlineData("GET", "/api", false)]
    [InlineData("GET", "/api/v1/products", false)]
    [InlineData("GET", "/API/v1/products", false)]
    [InlineData("GET", "/health/readiness", false)]
    [InlineData("GET", "/health/liveness", false)]
    [InlineData("GET", "/alive", false)]
    [InlineData("GET", "/healthiness", false)]
    [InlineData("GET", "/liveness", false)]
    [InlineData("GET", "/health/live", false)]
    [InlineData("GET", "/openapi/v1.json", false)]
    public void ARequestIsTheWebApps_OnlyWhenItReadsAPathTheApiDoesNotAnswer(string method, string path, bool expected) =>
        Assert.Equal(expected, StarterApp.Application.Infrastructure.WebApp.WebAppHosting.IsWebAppRequest(Request(method, path)));

    [Fact]
    public void TheRoot_IsTheConfiguredFolderOrWwwroot_AndOnlyWhenItHoldsAShell()
    {
        var content = Directory.CreateTempSubdirectory("starterapp-root-").FullName;
        var empty = new ConfigurationBuilder().Build();
        var configured = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["WebApp:Root"] = "site" }).Build();

        Assert.Null(StarterApp.Application.Infrastructure.WebApp.WebAppHosting.ResolveRoot(empty, content));
        Directory.CreateDirectory(Path.Combine(content, "wwwroot"));
        File.WriteAllText(Path.Combine(content, "wwwroot", "index.html"), "<html></html>");
        Assert.Equal(Path.Combine(content, "wwwroot"), StarterApp.Application.Infrastructure.WebApp.WebAppHosting.ResolveRoot(empty, content));
        Assert.Null(StarterApp.Application.Infrastructure.WebApp.WebAppHosting.ResolveRoot(configured, content));
        Directory.CreateDirectory(Path.Combine(content, "site"));
        File.WriteAllText(Path.Combine(content, "site", "index.html"), "<html></html>");
        Assert.Equal(Path.Combine(content, "site"), StarterApp.Application.Infrastructure.WebApp.WebAppHosting.ResolveRoot(configured, content));
    }
}
