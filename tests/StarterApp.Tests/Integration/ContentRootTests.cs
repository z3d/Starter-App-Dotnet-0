using Microsoft.AspNetCore.Hosting;

namespace StarterApp.Tests.Integration;

// CI runs this assembly in a checkout it did not build in (.github/actions/build-output), where MvcTestingAppManifest.json must be rewritten.
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class ContentRootTests(ApiTestFixture fixture)
{
    [Fact]
    public void TheApiUnderTest_ReadsItsFilesFromTheCheckoutTheTestsRunIn()
    {
        var environment = fixture.Services.GetRequiredService<IWebHostEnvironment>();

        Assert.StartsWith(TestPaths.RepoRoot + Path.DirectorySeparatorChar, AppContext.BaseDirectory, StringComparison.Ordinal);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(TestPaths.RepoRoot, "src", "StarterApp.Api")),
            Path.GetFullPath(environment.ContentRootPath).TrimEnd(Path.DirectorySeparatorChar));
    }
}
