using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Integration;

// The sample's routes require no issuer, so these stand in for a derived project's: the real identity pipeline, two issuers, and route
// groups that are each for one of them. No database: nothing here reaches a handler that needs one.
internal static class IssuerRouteHost
{
    public const string StaffOnly = "/api/v1/staff-only";
    public const string CustomersOnly = "/api/v1/customers-only";
    public const string Either = "/api/v1/either";

    public static async Task<WebApplication> StartAsync(Action<WebApplication>? moreRoutes = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(TwoIssuerTestIdentity.NoFlatIssuer);
        builder.Configuration.AddInMemoryCollection(TwoIssuerTestIdentity.Configuration);
        builder.Services.AddProblemDetails();
        builder.Services.AddApiOpenApi();
        builder.Services.AddJwtIdentity(builder.Configuration, builder.Environment);
        builder.Services.AddKeyedSingleton<IDistributedCache>(BrowserSessionStore.CacheServiceKey,
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));
        TestJwtIdentity.ConfigureTestJwtValidation(builder.Services);
        TwoIssuerTestIdentity.ConfigureCustomersValidation(builder.Services);

        var app = builder.Build();
        app.UseRouting();
        app.UseJwtIdentity();

        Map(app.MapGroup(StaffOnly).RequireAuthorization().RequireIssuer(TwoIssuerTestIdentity.Staff));
        Map(app.MapGroup(CustomersOnly).RequireAuthorization().RequireIssuer(TwoIssuerTestIdentity.Customers));
        app.MapGet(Either, () => Results.Ok()).RequireAuthorization().RequireIssuer(TwoIssuerTestIdentity.Staff, TwoIssuerTestIdentity.Customers).RequireScope("settings:read");
        moreRoutes?.Invoke(app);

        await app.StartAsync();
        return app;
    }

    private static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/", () => Results.Ok()).RequireScope("settings:read");
        group.MapPost("/", () => Results.Ok()).RequireScope("settings:write").SecuredBy2Fa();
    }
}
