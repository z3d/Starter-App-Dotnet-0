using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using StarterApp.Application.Infrastructure.Identity.Session;
using static StarterApp.Tests.Integration.TwoIssuerTestIdentity;

namespace StarterApp.Tests.Integration;

// Browser sign-in with two issuers: the sign-in names its issuer, and the session it makes belongs to that issuer from then on.
[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class TwoIssuerBrowserSessionTests : IAsyncLifetime
{
    private const string WebOrigin = "https://web.example.test";
    private const string StaffProvider = "https://staff-idp.example.test";
    private const string CustomersProvider = "https://customers-idp.example.test";
    private const string StaffSecret = "staff-session-secret";
    private const string CustomersSecret = "customers-session-secret";
    private const string SharedSubject = "same-person-id";

    private readonly ApiTestFixture _fixture;

    public TwoIssuerBrowserSessionTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    public ValueTask InitializeAsync() => new(_fixture.ResetDatabaseAsync());

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task EachIssuersSignIn_UsesItsOwnClient_AndMakesASessionOfThatIssuer()
    {
        await using var rig = new Rig(_fixture);
        using var staff = rig.NewBrowser();
        using var customer = rig.NewBrowser();

        var login = await customer.GetAsync($"{BrowserSessionEndpoints.LoginPath}?issuer={Customers}");
        Assert.StartsWith($"{CustomersProvider}/authorize?", login.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal("customers-web", QueryHelpers.ParseQuery(login.Headers.Location.Query)["client_id"]);
        await Rig.CompleteAsync(customer, login);
        await Rig.SignInAsync(staff, Staff);

        var exchanges = rig.Provider.Requests.Where(request => request.Form["grant_type"] == "authorization_code").ToList();
        Assert.Contains(exchanges, request => request.Host == "customers-idp.example.test" && request.Authorization == Basic("customers-web", CustomersSecret));
        Assert.Contains(exchanges, request => request.Host == "staff-idp.example.test" && request.Authorization == Basic("staff-web", StaffSecret));

        var customerSession = (await customer.GetFromJsonAsync<BrowserSessionResponse>(BrowserSessionEndpoints.SessionPath))!;
        var staffSession = (await staff.GetFromJsonAsync<BrowserSessionResponse>(BrowserSessionEndpoints.SessionPath))!;
        Assert.Equal((Customers, $"{Customers}#{SharedSubject}"), (customerSession.Issuer, customerSession.Subject));
        Assert.Equal((Staff, SharedSubject), (staffSession.Issuer, staffSession.Subject));
        Assert.Equal(HttpStatusCode.OK, (await customer.GetAsync("/api/v1/settings/appearance")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/v1/settings/appearance")).StatusCode);
    }

    [Fact]
    public async Task ASession_IsDescribedThroughItsIssuersClaimMapping_NotByFixedClaimNames()
    {
        await using var rig = new Rig(_fixture);
        using var customer = rig.NewBrowser();
        rig.Provider.CustomersExtraClaims = new Dictionary<string, object> { ["scope"] = "from-a-claim-this-issuer-does-not-map", ["amr"] = "not-this-issuers-method-claim" };
        await Rig.SignInAsync(customer, Customers);

        var session = (await customer.GetFromJsonAsync<BrowserSessionResponse>(BrowserSessionEndpoints.SessionPath))!;

        var expected = TestJwtIdentity.DefaultScopes.Split(' ').Except(ElevatedScopes.All).Order(StringComparer.Ordinal);
        Assert.Equal(expected, session.Scope.Split(' ').Order(StringComparer.Ordinal));
        Assert.Equal(["mfa", CustomersMfaAcr], session.AuthenticationMethods.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("partners")]
    [InlineData("Customers")]
    [InlineData("https://evil.example.test/")]
    [InlineData("")]
    public async Task AnIssuerThatIsNotConfigured_IsABadRequest(string issuer)
    {
        await using var rig = new Rig(_fixture);

        var response = await rig.NewBrowser().GetAsync($"{BrowserSessionEndpoints.LoginPath}?issuer={Uri.EscapeDataString(issuer)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task WithNoIssuerNamed_TheSignInIsTheDefaultIssuers()
    {
        await using var rig = new Rig(_fixture);

        var login = await rig.NewBrowser().GetAsync(BrowserSessionEndpoints.LoginPath);

        Assert.StartsWith($"{StaffProvider}/authorize?", login.Headers.Location!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSameSubject_InTwoIssuersSessions_IsTwoPeople()
    {
        await using var rig = new Rig(_fixture);
        using var staff = rig.NewBrowser();
        using var customer = rig.NewBrowser();
        await Rig.SignInAsync(staff, Staff);
        await Rig.SignInAsync(customer, Customers);

        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/products")
        {
            Content = JsonContent.Create(new CreateProductCommand { Name = "Staff's", Description = "s", Price = 1m, Currency = "USD", Stock = 1 }),
        };
        create.Headers.Add(BrowserSessionEndpoints.CsrfHeader, (await staff.GetFromJsonAsync<BrowserSessionResponse>(BrowserSessionEndpoints.SessionPath))!.CsrfToken);
        var created = await staff.SendAsync(create);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = (await created.Content.ReadFromJsonAsync<ProductDto>())!;

        Assert.Equal(HttpStatusCode.NotFound, (await customer.GetAsync($"/api/v1/products/{product.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"/api/v1/products/{product.Id}")).StatusCode);
    }

    [Fact]
    public async Task RefreshAndSignOut_GoToTheIssuerTheSessionSignedInWith()
    {
        await using var rig = new Rig(_fixture);
        using var customer = rig.NewBrowser();
        await Rig.SignInAsync(customer, Customers);

        rig.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.OK, (await customer.GetAsync("/api/v1/settings/appearance")).StatusCode);
        var refresh = Assert.Single(rig.Provider.Requests, request => request.Form["grant_type"] == "refresh_token");
        Assert.Equal(("customers-idp.example.test", "customers-web"), (refresh.Host, refresh.Form["client_id"]));

        var csrf = (await customer.GetFromJsonAsync<BrowserSessionResponse>(BrowserSessionEndpoints.SessionPath))!.CsrfToken!;
        using var logout = new HttpRequestMessage(HttpMethod.Post, BrowserSessionEndpoints.LogoutPath);
        logout.Headers.Add(BrowserSessionEndpoints.CsrfHeader, csrf);
        logout.Headers.Add("Accept", "application/json");
        var signedOut = await (await customer.SendAsync(logout)).Content.ReadFromJsonAsync<SignOutResponse>();

        Assert.StartsWith($"{CustomersProvider}/logout?", signedOut!.Location, StringComparison.Ordinal);
        Assert.Equal("customers-web", QueryHelpers.ParseQuery(new Uri(signedOut.Location).Query)["client_id"]);
        Assert.Contains(rig.Provider.Requests, request => request.Path == "/revoke" && request.Host == "customers-idp.example.test");
        Assert.DoesNotContain(rig.Provider.Requests, request => request.Host == "staff-idp.example.test");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task ASessionWhoseIssuerIsNoLongerConfigured_Ends_AndItsTokensAreSentNowhere(int minutesUntilTheAccessTokenExpires)
    {
        await using var rig = new Rig(_fixture);
        using var browser = rig.NewBrowser();
        var cookie = await rig.SaveSessionOfARemovedIssuerAsync(TimeSpan.FromMinutes(minutesUntilTheAccessTokenExpires));

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/settings/appearance");
        request.Headers.Add("Cookie", $"{BrowserSessionCookies.Session}={cookie}");
        using var response = await browser.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("expired", Assert.Single(response.Headers.GetValues(BrowserSessionEndpoints.EndedHeader)));
        Assert.Empty(rig.Provider.Requests);
        var stored = await rig.Sessions.GetSessionAsync(cookie, CancellationToken.None);
        Assert.Equal(("expired", null, null), (stored!.EndedBecause, stored.AccessToken, stored.RefreshToken));
    }

    [Fact]
    public async Task SigningOutOfASessionWhoseIssuerIsNoLongerConfigured_RevokesNothing_AndGoesToNoProvider()
    {
        await using var rig = new Rig(_fixture);
        using var browser = rig.NewBrowser();
        var cookie = await rig.SaveSessionOfARemovedIssuerAsync(TimeSpan.FromMinutes(5));

        using var logout = new HttpRequestMessage(HttpMethod.Post, BrowserSessionEndpoints.LogoutPath);
        logout.Headers.Add("Cookie", $"{BrowserSessionCookies.Session}={cookie}");
        logout.Headers.Add(BrowserSessionEndpoints.CsrfHeader, Rig.RemovedIssuerCsrf);
        logout.Headers.Add("Accept", "application/json");
        var signedOut = await (await browser.SendAsync(logout)).Content.ReadFromJsonAsync<SignOutResponse>();

        Assert.Equal($"{BrowserSessionEndpoints.SignedOutPage}?reason=signed-out", signedOut!.Location);
        Assert.Empty(rig.Provider.Requests);
        Assert.Null(await rig.Sessions.GetSessionAsync(cookie, CancellationToken.None));
    }

    [Fact]
    public async Task ACallbackNamingAnotherIssuer_IsRefused()
    {
        await using var rig = new Rig(_fixture);
        using var browser = rig.NewBrowser();

        var login = await browser.GetAsync($"{BrowserSessionEndpoints.LoginPath}?issuer={Customers}");
        var state = QueryHelpers.ParseQuery(login.Headers.Location!.Query)["state"].ToString();
        var callback = await browser.GetAsync($"{BrowserSessionEndpoints.CallbackPath}?code=the-code&state={Uri.EscapeDataString(state)}&iss={Uri.EscapeDataString(TestJwtIdentity.Issuer)}");

        Assert.Equal($"{BrowserSessionEndpoints.SignedOutPage}?reason=failed", callback.Headers.Location!.ToString());
        Assert.DoesNotContain(rig.Provider.Requests, request => request.Form["grant_type"] == "authorization_code");
    }

    [Fact]
    public async Task ASessionHoldingAnotherIssuersToken_HasNoIdentity()
    {
        await using var rig = new Rig(_fixture);
        using var browser = rig.NewBrowser();
        rig.Provider.CustomersAnswerWithStaffTokens = true;
        await Rig.SignInAsync(browser, Customers);

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/v1/settings/appearance")).StatusCode);
    }

    [Fact]
    public async Task TheSignInIssuers_AreListedByNameAndDisplayName_AndNothingElse()
    {
        await using var rig = new Rig(_fixture);

        var response = await rig.NewBrowser().GetAsync(BrowserSessionEndpoints.IssuersPath);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var listed = JsonSerializer.Deserialize<List<SignInIssuerResponse>>(body, JsonSerializerOptions.Web)!;
        Assert.Equal([(Customers, "Customers"), (Staff, "Staff")], listed.Select(issuer => (issuer.Name, issuer.DisplayName)));
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("-web", body, StringComparison.Ordinal);
        Assert.DoesNotContain("example.test", body, StringComparison.Ordinal);
    }

    private static string Basic(string clientId, string secret) =>
        $"Basic {Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{clientId}:{secret}"))}";

    private sealed class Rig : IAsyncDisposable
    {
        private readonly WebApplicationFactory<IApiMarker> _factory;

        public Rig(ApiTestFixture fixture)
        {
            _factory = Host(fixture, new Dictionary<string, string?>
            {
                ["Identity:Session:WebOrigin"] = WebOrigin,
                ["Identity:Issuers:staff:Session:ClientId"] = "staff-web",
                ["Identity:Issuers:staff:Session:ClientSecret"] = StaffSecret,
                ["Identity:Issuers:staff:Session:Scope"] = "openid " + TestJwtIdentity.DefaultScopes,
                ["Identity:Issuers:customers:Session:ClientId"] = "customers-web",
                ["Identity:Issuers:customers:Session:ClientSecret"] = CustomersSecret,
                ["Identity:Issuers:customers:Session:Scope"] = "openid " + TestJwtIdentity.DefaultScopes,
            }, services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.AddHttpClient(IdentityProviderClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Provider);
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    options.ConfigurationManager = new Fixed(Discovery(StaffProvider, TestJwtIdentity.Issuer, TestJwtIdentity.SigningKey)));
                services.PostConfigure<JwtBearerOptions>(CustomersScheme, options =>
                    options.ConfigurationManager = new Fixed(Discovery(CustomersProvider, CustomersIssuer, CustomersSigningKey)));
            });
        }

        public ManualClock Clock { get; } = new(DateTimeOffset.UtcNow);

        public StubProviders Provider { get; } = new();

        public const string RemovedIssuerCsrf = "csrf-of-a-removed-issuer";

        public BrowserSessionStore Sessions => _factory.Services.GetRequiredService<BrowserSessionStore>();

        // What a deployment holds after an issuer is taken out of its settings while that issuer's people are signed in.
        public async Task<string> SaveSessionOfARemovedIssuerAsync(TimeSpan accessTokenLasts)
        {
            var cookie = BrowserSessionStore.NewSecret();
            var now = Clock.GetUtcNow();
            await Sessions.SaveSessionAsync(cookie, new BrowserSessionRecord
            {
                AccessToken = CustomerToken(SharedSubject),
                RefreshToken = "refresh-of-a-removed-issuer",
                IdToken = "id-of-a-removed-issuer",
                AccessTokenExpiresAt = now + accessTokenLasts,
                CreatedAt = now,
                LastSeenAt = now,
                CsrfToken = RemovedIssuerCsrf,
                Issuer = "partners",
            }, TimeSpan.FromHours(1), CancellationToken.None);
            return cookie;
        }

        public HttpClient NewBrowser() =>
            _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

        public static async Task SignInAsync(HttpClient browser, string issuer) =>
            await CompleteAsync(browser, await browser.GetAsync($"{BrowserSessionEndpoints.LoginPath}?issuer={issuer}"));

        public static async Task CompleteAsync(HttpClient browser, HttpResponseMessage login)
        {
            var state = QueryHelpers.ParseQuery(login.Headers.Location!.Query)["state"].ToString();
            var callback = await browser.GetAsync($"{BrowserSessionEndpoints.CallbackPath}?code=the-code&state={Uri.EscapeDataString(state)}");
            Assert.Equal("/", callback.Headers.Location!.ToString());
        }

        public ValueTask DisposeAsync() => _factory.DisposeAsync();

        private static OpenIdConnectConfiguration Discovery(string origin, string issuer, Microsoft.IdentityModel.Tokens.SecurityKey key)
        {
            var configuration = new OpenIdConnectConfiguration
            {
                Issuer = issuer,
                AuthorizationEndpoint = $"{origin}/authorize",
                TokenEndpoint = $"{origin}/token",
                EndSessionEndpoint = $"{origin}/logout",
            };
            configuration.AdditionalData["revocation_endpoint"] = $"{origin}/revoke";
            configuration.SigningKeys.Add(key);
            return configuration;
        }
    }

    private sealed class Fixed(OpenIdConnectConfiguration configuration) : IConfigurationManager<OpenIdConnectConfiguration>
    {
        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel) => Task.FromResult(configuration);

        public void RequestRefresh()
        {
        }
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed record ProviderRequest(string Host, string Path, Dictionary<string, string> Form, string Authorization);

    private sealed class StubProviders : HttpMessageHandler
    {
        public List<ProviderRequest> Requests { get; } = [];

        public bool CustomersAnswerWithStaffTokens { get; set; }

        public IReadOnlyDictionary<string, object>? CustomersExtraClaims { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken)).ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
            if (!form.ContainsKey("grant_type"))
                form["grant_type"] = string.Empty;
            lock (Requests)
                Requests.Add(new ProviderRequest(request.RequestUri!.Host, request.RequestUri.AbsolutePath, form, request.Headers.Authorization?.ToString() ?? string.Empty));

            if (request.RequestUri.AbsolutePath == "/revoke")
                return new HttpResponseMessage(HttpStatusCode.OK);

            var customers = request.RequestUri.Host == "customers-idp.example.test";
            var token = customers && !CustomersAnswerWithStaffTokens ? CustomerToken(SharedSubject, extraClaims: CustomersExtraClaims) : TestJwtIdentity.CreateToken(subject: SharedSubject);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new Dictionary<string, object>
                {
                    ["access_token"] = token,
                    ["refresh_token"] = $"refresh-{Requests.Count}",
                    ["id_token"] = "id-1",
                    ["token_type"] = "Bearer",
                    ["expires_in"] = 300,
                }),
            };
        }
    }
}
