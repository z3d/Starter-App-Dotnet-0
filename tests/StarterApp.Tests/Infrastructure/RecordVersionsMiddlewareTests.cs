using Microsoft.AspNetCore.TestHost;

namespace StarterApp.Tests.Infrastructure;

public class RecordVersionsMiddlewareTests
{
    // The interceptor hears of a save before the transaction around it is committed, so a request that then failed has a version to tell that never was.
    [Theory]
    [InlineData(200, "7:500:501")]
    [InlineData(204, "7:500:501")]
    [InlineData(400, null)]
    [InlineData(409, null)]
    [InlineData(500, null)]
    public async Task AVersionIsToldOf_OnlyWhenTheRequestDidWhatItWasAsked(int status, string? told)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped<RecordVersions>();
        await using var app = builder.Build();
        app.UseMiddleware<RecordVersionsMiddleware>();
        app.Run(context =>
        {
            context.RequestServices.GetRequiredService<RecordVersions>().Moved(7, 500, 501);
            context.Response.StatusCode = status;
            return Task.CompletedTask;
        });
        await app.StartAsync(TestContext.Current.CancellationToken);

        using var response = await app.GetTestClient().GetAsync("/", TestContext.Current.CancellationToken);
        Assert.Equal(told, response.Headers.TryGetValues(RecordVersions.Header, out var moves) ? Assert.Single(moves) : null);
    }
}
