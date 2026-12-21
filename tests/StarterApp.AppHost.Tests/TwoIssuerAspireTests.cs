using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aspire.Hosting;
using Aspire.Hosting.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure;
using StarterApp.Application.Infrastructure.Identity;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.AppHost.Tests;

// The AppHost with Identity:SecondRealm=true: the API trusts the starterapp realm and the starterapp-customers realm as two issuers.
// The default collection boots with it off, so this collection boots its own stack, alone, after the others are done with theirs.
public sealed class TwoIssuerAspireFixture : AspireE2EFixture
{
    protected override IReadOnlyList<string> AppHostSettings => ["--Identity:SecondRealm=true"];
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TwoIssuerAspireCollection : ICollectionFixture<TwoIssuerAspireFixture>
{
    public const string Name = "Aspire E2E two issuers";
}

[Collection(TwoIssuerAspireCollection.Name)]
public class TwoIssuerAspireTests
{
    private const string CustomersRealm = "starterapp-customers";
    private const string StaffScopes = "openid settings:read";

    // A product sets these to a route its customers may read and to the scopes its customers realm offers.
    private const string CustomerReadableRoute = "/api/v1/settings/appearance";
    private const string CustomerScopes = "openid settings:read";

    private readonly TwoIssuerAspireFixture _fixture;

    public TwoIssuerAspireTests(TwoIssuerAspireFixture fixture)
    {
        _fixture = fixture;
    }

    [AspireFact]
    public async Task ATokenFromEachRealm_IsAccepted_AsItsOwnIssuer()
    {
        using var staff = _fixture.CreateApiClient();
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/v1/settings/appearance")).StatusCode);

        using var customer = ApiClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, CustomerReadableRoute);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await CustomerTokenAsync());
        Assert.Equal(HttpStatusCode.OK, (await customer.SendAsync(request)).StatusCode);
    }

    // The platform's routes require no issuer, so a host built from the same identity code stands in for a derived project's route,
    // validating the realms' real tokens against their real discovery documents and keys.
    [AspireFact]
    public async Task ARouteForOneRealm_RefusesTheOtherRealmsValidToken_With403()
    {
        await using var host = await RouteHostAsync();
        using var client = new HttpClient(new HttpClientHandler { CheckCertificateRevocationList = true }) { BaseAddress = new Uri(host.Urls.First()) };

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/staff-only", await StaffPasswordTokenAsync())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(client, "/staff-only", await CustomerTokenAsync())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, "/customers-only", await CustomerTokenAsync())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(client, "/customers-only", await StaffPasswordTokenAsync())).StatusCode);
    }

    [AspireFact]
    public async Task BrowserSignIn_WorksThroughEachRealm()
    {
        foreach (var (issuer, username, subject, route) in new[]
                 {
                     ("starterapp", "dev-user", "dev-user", "/api/v1/settings/appearance"),
                     (CustomersRealm, "dev-customer", $"{CustomersRealm}#dev-customer", CustomerReadableRoute),
                 })
        {
            using var browser = new Browser(_fixture.App);
            var session = await browser.SignInAsync(issuer, username, "dev-password");

            Assert.Equal(issuer, session.GetProperty("issuer").GetString());
            Assert.Equal(subject, session.GetProperty("subject").GetString());
            Assert.Equal(HttpStatusCode.OK, (await browser.Api.GetAsync(route)).StatusCode);
        }
    }

    [AspireFact]
    public async Task TheSignInIssuers_AreBothRealms()
    {
        using var client = ApiClient();

        var body = await client.GetStringAsync("/api/auth/issuers");

        using var json = JsonDocument.Parse(body);
        Assert.Equal(["starterapp", CustomersRealm], json.RootElement.EnumerateArray().Select(issuer => issuer.GetProperty("name").GetString()).Order(StringComparer.Ordinal));
    }

    private HttpClient ApiClient() =>
        new(new HttpClientHandler { AllowAutoRedirect = false, CheckCertificateRevocationList = true, ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator })
        {
            BaseAddress = _fixture.App.GetEndpoint("api", "https"),
        };

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private Task<string> CustomerTokenAsync() => PasswordTokenAsync(CustomersRealm, "starterapp-customers-web", "dev-customer", CustomerScopes);

    private Task<string> StaffPasswordTokenAsync() => PasswordTokenAsync("starterapp", "starterapp-web", "dev-user", StaffScopes);

    private async Task<string> PasswordTokenAsync(string realm, string clientId, string username, string scopes)
    {
        using var keycloak = _fixture.App.CreateHttpClient("keycloak", "http");
        using var response = await keycloak.PostAsync($"/realms/{realm}/protocol/openid-connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = clientId,
            ["username"] = username,
            ["password"] = "dev-password",
            ["scope"] = scopes,
        }));
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("access_token").GetString()!;
    }

    private async Task<WebApplication> RouteHostAsync()
    {
        var keycloak = _fixture.App.GetEndpoint("keycloak", "http").ToString().TrimEnd('/');
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development", ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:Audience"] = "",
            ["Identity:ClockSkewSeconds"] = "30",
            ["Identity:DefaultIssuer"] = "starterapp",
            ["Identity:Issuers:starterapp:Authority"] = $"{keycloak}/realms/starterapp",
            ["Identity:Issuers:starterapp:Audience"] = "starterapp-api",
            ["Identity:Issuers:starterapp:RequireHttpsMetadata"] = "false",
            [$"Identity:Issuers:{CustomersRealm}:Authority"] = $"{keycloak}/realms/{CustomersRealm}",
            [$"Identity:Issuers:{CustomersRealm}:Audience"] = "starterapp-customers-api",
            [$"Identity:Issuers:{CustomersRealm}:RequireHttpsMetadata"] = "false",
        });
        builder.Services.AddProblemDetails();
        builder.Services.AddJwtIdentity(builder.Configuration, builder.Environment);
        builder.Services.AddKeyedSingleton<IDistributedCache>(BrowserSessionStore.CacheServiceKey,
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())));

        var app = builder.Build();
        app.UseRouting();
        app.UseJwtIdentity();
        app.MapGet("/staff-only", () => Results.Ok()).RequireAuthorization().RequireIssuer("starterapp");
        app.MapGet("/customers-only", () => Results.Ok()).RequireAuthorization().RequireIssuer(CustomersRealm);
        await app.StartAsync();
        return app;
    }

    // Signs in as a browser would, over HTTP: the API's sign-in, Keycloak's form, and the callback, holding the cookies each sets.
    private sealed class Browser : IDisposable
    {
        private readonly HttpClientHandler _handler = new()
        {
            AllowAutoRedirect = false,
            CheckCertificateRevocationList = true,
            UseCookies = true,
            CookieContainer = new CookieContainer(),
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
        };

        // Keycloak's sign-in cookies are Secure, which a browser still sends to http://localhost and CookieContainer does not.
        private readonly HttpClientHandler _keycloakHandler = new() { AllowAutoRedirect = false, CheckCertificateRevocationList = true, UseCookies = false };

        public Browser(DistributedApplication app)
        {
            Api = new HttpClient(_handler, disposeHandler: false) { BaseAddress = app.GetEndpoint("api", "https") };
            Keycloak = new HttpClient(_keycloakHandler, disposeHandler: false);
        }

        public HttpClient Api { get; }

        private HttpClient Keycloak { get; }

        public async Task<JsonElement> SignInAsync(string issuer, string username, string password)
        {
            var login = await Api.GetAsync($"/api/auth/login?issuer={issuer}&returnTo=/");
            Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
            using var form = await Keycloak.GetAsync(login.Headers.Location);
            var cookies = string.Join("; ", form.Headers.TryGetValues("Set-Cookie", out var set) ? set.Select(cookie => cookie.Split(';')[0]) : []);
            var page = await form.Content.ReadAsStringAsync();
            var action = WebUtility.HtmlDecode(Regex.Match(page, "<form[^>]*id=\"kc-form-login\"[^>]*action=\"([^\"]+)\"").Groups[1].Value);
            Assert.False(string.IsNullOrEmpty(action), $"{issuer}: the sign-in did not reach Keycloak's form");
            using var post = new HttpRequestMessage(HttpMethod.Post, action)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["username"] = username,
                    ["password"] = password,
                    ["credentialId"] = string.Empty,
                }),
            };
            post.Headers.Add("Cookie", cookies);
            var done = await Keycloak.SendAsync(post);
            Assert.Equal(HttpStatusCode.Found, done.StatusCode);
            var callback = await Api.GetAsync($"/api/auth/callback{done.Headers.Location!.Query}");
            Assert.Equal("/", callback.Headers.Location?.ToString());

            using var session = JsonDocument.Parse(await Api.GetStringAsync("/api/auth/session"));
            return session.RootElement.Clone();
        }

        public void Dispose()
        {
            Api.Dispose();
            Keycloak.Dispose();
            _handler.Dispose();
            _keycloakHandler.Dispose();
        }
    }
}
