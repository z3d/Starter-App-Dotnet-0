using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using StarterApp.Application.Infrastructure.Identity.Session;
using StarterApp.Tests.Infrastructure.Identity;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class BrowserSessionTests
{
    private const string WebOrigin = "https://web.example.test";
    private const string ProviderOrigin = "https://stub-idp.example.test";
    private const string ClientSecret = "session-test-secret";

    private readonly ApiTestFixture _fixture;

    public BrowserSessionTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SignIn_SendsThePersonToTheProvider_WithPkceAndState_AndBindsTheBrowser()
    {
        await using var rig = new Rig(_fixture);

        var response = await rig.Client.GetAsync($"{BrowserSessionEndpoints.LoginPath}?returnTo=/orders");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith($"{ProviderOrigin}/authorize?", location.ToString(), StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("starterapp-session", query["client_id"]);
        Assert.Equal($"{WebOrigin}{BrowserSessionEndpoints.CallbackPath}", query["redirect_uri"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.False(string.IsNullOrEmpty(query["state"]));
        Assert.False(string.IsNullOrEmpty(query["code_challenge"]));
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith(BrowserSessionCookies.SignIn, StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SignedIn_TheBrowserHoldsOnlyAStrictHttpOnlyCookie_AndTheApiAnswersIt()
    {
        await using var rig = new Rig(_fixture);

        var callback = await rig.SignInAsync("/orders?page=2");

        Assert.Equal("/orders?page=2", callback.Headers.Location!.ToString());
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), value => value.StartsWith(BrowserSessionCookies.Session, StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);

        var exchange = Assert.Single(rig.Provider.Requests, request => request["grant_type"] == "authorization_code");
        Assert.Equal("the-code", exchange["code"]);
        Assert.False(string.IsNullOrEmpty(exchange["code_verifier"]));
        Assert.Equal($"Basic {Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"starterapp-session:{ClientSecret}"))}", rig.Provider.Authorizations.Single());

        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);

        var sessionResponse = await rig.Client.GetAsync(BrowserSessionEndpoints.SessionPath);
        var body = await sessionResponse.Content.ReadAsStringAsync();
        var session = JsonSerializer.Deserialize<BrowserSessionResponse>(body, JsonSerializerOptions.Web)!;
        Assert.Equal(TestJwtIdentity.DefaultSubject, session.Subject);
        Assert.Equal(TestJwtIdentity.DefaultTenantId, session.TenantId);
        Assert.Contains("mfa", session.AuthenticationMethods);
        Assert.False(string.IsNullOrEmpty(session.CsrfToken));
        Assert.DoesNotContain(rig.Provider.LastAccessToken!, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASession_OutlivesTheApiHostThatMadeIt()
    {
        string cookie;
        await using (var first = new Rig(_fixture))
        {
            var callback = await first.SignInAsync();
            cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), value => value.StartsWith(BrowserSessionCookies.Session + "=", StringComparison.Ordinal)).Split(';')[0];
        }

        await using var second = new Rig(_fixture);
        using var browser = second.NewBrowserWithoutCookieJar();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/settings/appearance");
        request.Headers.Add("Cookie", cookie);

        Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task AChange_WithoutTheSessionsCsrfToken_IsRefused_AndWithItGoesThrough()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();
        var appearance = new { palette = "sky" };

        var refused = await rig.Client.PutAsJsonAsync("/api/v1/settings/appearance", appearance);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains(BrowserSessionEndpoints.CsrfHeader, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var wrong = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings/appearance") { Content = JsonContent.Create(appearance) };
        wrong.Headers.Add(BrowserSessionEndpoints.CsrfHeader, "not-the-token");
        Assert.Equal(HttpStatusCode.Forbidden, (await rig.Client.SendAsync(wrong)).StatusCode);

        using var right = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings/appearance") { Content = JsonContent.Create(appearance) };
        right.Headers.Add(BrowserSessionEndpoints.CsrfHeader, await rig.CsrfTokenAsync());
        Assert.Equal(HttpStatusCode.OK, (await rig.Client.SendAsync(right)).StatusCode);
    }

    [Fact]
    public async Task TheCallback_RefusesAStateItDidNotIssue_AnotherBrowsersSignIn_AndAReplay()
    {
        await using var rig = new Rig(_fixture);

        var unknown = await rig.Client.GetAsync($"{BrowserSessionEndpoints.CallbackPath}?code=the-code&state=made-up");
        Assert.Equal($"{BrowserSessionEndpoints.SignedOutPage}?reason=failed", unknown.Headers.Location!.ToString());

        var login = await rig.Client.GetAsync(BrowserSessionEndpoints.LoginPath);
        var state = QueryHelpers.ParseQuery(login.Headers.Location!.Query)["state"].ToString();
        using var otherBrowser = rig.NewBrowser();
        var stolen = await otherBrowser.GetAsync($"{BrowserSessionEndpoints.CallbackPath}?code=the-code&state={state}");
        Assert.Equal($"{BrowserSessionEndpoints.SignedOutPage}?reason=failed", stolen.Headers.Location!.ToString());
        Assert.False(stolen.Headers.TryGetValues("Set-Cookie", out var set) && set.Any(value => value.StartsWith(BrowserSessionCookies.Session + "=", StringComparison.Ordinal) && !value.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase)));

        var first = await rig.SignInAsync();
        Assert.Equal("/", first.Headers.Location!.ToString());
        Assert.Single(rig.Provider.Requests, request => request["grant_type"] == "authorization_code");
    }

    [Fact]
    public async Task ReturnTo_OnlyEverNamesAPathOnThisSite()
    {
        Assert.Equal("/orders", BrowserSessionEndpoints.LocalPath("/orders"));
        Assert.Equal("/", BrowserSessionEndpoints.LocalPath("https://evil.example"));
        Assert.Equal("/", BrowserSessionEndpoints.LocalPath("//evil.example"));
        Assert.Equal("/", BrowserSessionEndpoints.LocalPath("/\\evil.example"));
        Assert.Equal("/", BrowserSessionEndpoints.LocalPath(null));
        Assert.Equal("/orders?page=2&sort=name#top", BrowserSessionEndpoints.LocalPath("/orders?page=2&sort=name#top"));
        foreach (var control in new[] { '\t', '\r', '\n', '\0', '\u001f', '\u007f', '\u0085' })
        {
            Assert.Equal("/", BrowserSessionEndpoints.LocalPath($"/{control}/evil.example"));
            Assert.Equal("/", BrowserSessionEndpoints.LocalPath($"/orders{control}"));
        }

        Assert.Equal("/", BrowserSessionEndpoints.LocalPath("/orders\\evil.example"));

        await using var rig = new Rig(_fixture);
        var callback = await rig.SignInAsync("//evil.example/x");
        Assert.Equal("/", callback.Headers.Location!.ToString());
    }

    [Fact]
    public async Task ReturnTo_WithATabABrowserWouldDrop_SendsThePersonHome()
    {
        await using var rig = new Rig(_fixture);

        var callback = await rig.SignInAsync("/\t/evil.example");

        Assert.Equal("/", callback.Headers.Location!.ToString());
    }

    [Fact]
    public async Task ASessionLeftIdle_Ends_SaysWhy_AndRevokesItsRefreshToken()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        rig.Clock.Advance(TimeSpan.FromMinutes(31));
        var response = await rig.Client.GetAsync("/api/v1/settings/appearance");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("idle", response.Headers.GetValues(BrowserSessionEndpoints.EndedHeader).Single());
        Assert.Contains(rig.Provider.Requests, request => request.ContainsKey("token_type_hint") && request["token"] == "refresh-1");

        rig.Clock.Advance(TimeSpan.FromMinutes(-31));
        Assert.Equal(HttpStatusCode.Unauthorized, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
    }

    [Fact]
    public async Task ASessionAtExactlyItsMaximumAge_Ends_AndSaysWhy()
    {
        await using var rig = new Rig(_fixture, idleMinutes: 1440);
        await rig.SignInAsync();

        rig.Clock.Advance(TimeSpan.FromHours(10));
        var response = await rig.Client.GetAsync("/api/v1/settings/appearance");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("expired", response.Headers.GetValues(BrowserSessionEndpoints.EndedHeader).Single());
        Assert.Contains(rig.Provider.Requests, request => request.ContainsKey("token_type_hint") && request["token"] == "refresh-1");
    }

    [Fact]
    public async Task AnAccessTokenNearItsEnd_IsRefreshed_AndARefusedRefreshEndsTheSession()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
        Assert.Contains(rig.Provider.Requests, request => request["grant_type"] == "refresh_token" && request["refresh_token"] == "refresh-1");

        rig.Provider.RefuseRefresh = true;
        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        var refused = await rig.Client.GetAsync("/api/v1/settings/appearance");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal("expired", refused.Headers.GetValues(BrowserSessionEndpoints.EndedHeader).Single());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "{\"error\":\"slow_down\"}")]
    [InlineData(HttpStatusCode.Unauthorized, "{\"error\":\"invalid_client\"}")]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"invalid_request\"}")]
    [InlineData(HttpStatusCode.BadRequest, "not json")]
    public async Task ARefreshTheProviderCouldNotServe_LeavesTheSessionSignedIn_AndItsRefreshTokenUnrevoked(HttpStatusCode status, string body)
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        rig.Provider.RefreshAnswer = (status, body);
        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        var response = await rig.Client.GetAsync("/api/v1/settings/appearance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains(BrowserSessionEndpoints.EndedHeader));
        Assert.Contains(rig.Provider.Requests, request => request.GetValueOrDefault("grant_type") == "refresh_token");
        Assert.DoesNotContain(rig.Provider.Requests, request => request.ContainsKey("token_type_hint"));

        var refreshesSoFar = rig.Provider.Refreshes;
        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
        Assert.Equal(refreshesSoFar, rig.Provider.Refreshes);

        rig.Provider.RefreshAnswer = null;
        rig.Clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
        Assert.Equal(2, rig.Provider.Issued);
        Assert.Equal("refresh-1", rig.Provider.Requests.Last(request => request.GetValueOrDefault("grant_type") == "refresh_token")["refresh_token"]);
    }

    [Fact]
    public async Task ARefreshTheProviderCouldNotServe_IsPostedOnce()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        rig.Provider.RefreshAnswer = (HttpStatusCode.ServiceUnavailable, "{}");
        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        var response = await rig.Client.GetAsync("/api/v1/settings/appearance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains(BrowserSessionEndpoints.EndedHeader));
        Assert.Equal(1, rig.Provider.Refreshes);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("breaker")]
    public async Task ARefreshTheOutboundPipelineRefuses_LeavesTheSessionSignedIn(string rejection)
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        rig.Provider.RefreshThrows = rejection == "timeout" ? new Polly.Timeout.TimeoutRejectedException() : new Polly.CircuitBreaker.BrokenCircuitException();
        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        var response = await rig.Client.GetAsync("/api/v1/settings/appearance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains(BrowserSessionEndpoints.EndedHeader));
        Assert.Equal(1, rig.Provider.Refreshes);
    }

    [Fact]
    public async Task ARefreshThatFails_InAWayThatIsNotAnHttpError_LeavesTheSessionSignedIn()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        rig.Provider.RefreshAnswer = (HttpStatusCode.OK, "<html>the gateway's error page</html>");
        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        var malformed = await rig.Client.GetAsync("/api/v1/settings/appearance");
        Assert.Equal(HttpStatusCode.OK, malformed.StatusCode);
        Assert.False(malformed.Headers.Contains(BrowserSessionEndpoints.EndedHeader));

        rig.Provider.RefreshAnswer = (HttpStatusCode.OK, "{\"token_type\":\"Bearer\"}");
        rig.Clock.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);

        rig.Provider.RefreshAnswer = null;
        rig.Provider.RefreshThrows = new TimeoutException("the provider did not answer in time");
        rig.Clock.Advance(TimeSpan.FromSeconds(11));
        var timedOut = await rig.Client.GetAsync("/api/v1/settings/appearance");
        Assert.Equal(HttpStatusCode.OK, timedOut.StatusCode);
        Assert.False(timedOut.Headers.Contains(BrowserSessionEndpoints.EndedHeader));
        Assert.Equal(1, rig.Provider.Issued);
    }

    [Fact]
    public async Task TheCallback_AnswersItsFailurePage_WhenTheProvidersTokenAnswerIsMalformed()
    {
        await using var rig = new Rig(_fixture);
        rig.Provider.CodeAnswer = (HttpStatusCode.OK, "<html>the gateway's error page</html>");

        var callback = await rig.SignInAsync();

        Assert.Equal($"{BrowserSessionEndpoints.SignedOutPage}?reason=failed", callback.Headers.Location!.ToString());
    }

    [Fact]
    public async Task TwoRequestsInTheRefreshWindow_RefreshOnce_AndNeitherEndsTheSession()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();
        rig.Provider.RefreshTokensAreSingleUse = true;
        var release = rig.Provider.HoldRefreshes();

        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        var first = rig.Client.GetAsync("/api/v1/settings/appearance");
        await rig.Provider.RefreshArrived.WaitAsync(TimeSpan.FromSeconds(30));
        var second = rig.Client.GetAsync("/api/v1/settings/appearance");
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        release.SetResult();

        var responses = await Task.WhenAll(first, second);

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.All(responses, response => Assert.False(response.Headers.Contains(BrowserSessionEndpoints.EndedHeader)));
        Assert.Equal(1, rig.Provider.Refreshes);
        Assert.DoesNotContain(rig.Provider.Requests, request => request.ContainsKey("token_type_hint"));
        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
    }

    [Fact]
    public async Task ARefusedRefresh_ThatFindsAnotherInstanceAlreadyRefreshed_CarriesOnWithTheStoredTokens()
    {
        await using var rig = new Rig(_fixture);
        var callback = await rig.SignInAsync();
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), value => value.StartsWith(BrowserSessionCookies.Session + "=", StringComparison.Ordinal))
            .Split(';')[0][(BrowserSessionCookies.Session.Length + 1)..];
        var store = rig.Services.GetRequiredService<BrowserSessionStore>();

        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        rig.Provider.RefuseRefresh = true;
        rig.Provider.BeforeRefreshAnswer = async () =>
        {
            var session = (await store.GetSessionAsync(cookie, CancellationToken.None))!;
            session.AccessToken = TestJwtIdentity.CreateToken();
            session.RefreshToken = "refresh-from-the-other-instance";
            session.AccessTokenExpiresAt = rig.Clock.GetUtcNow().AddMinutes(5);
            await store.SaveSessionAsync(cookie, session, TimeSpan.FromHours(1), CancellationToken.None);
        };

        var response = await rig.Client.GetAsync("/api/v1/settings/appearance");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains(BrowserSessionEndpoints.EndedHeader));
        Assert.DoesNotContain(rig.Provider.Requests, request => request.ContainsKey("token_type_hint"));
        Assert.Equal("refresh-from-the-other-instance", (await store.GetSessionAsync(cookie, CancellationToken.None))!.RefreshToken);
    }

    [Fact]
    public async Task SignOut_NeedsTheCsrfToken_ThenEndsTheSessionHere_AndAtTheProvider()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        var refused = await rig.Client.PostAsync(BrowserSessionEndpoints.LogoutPath, new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        var signedOut = await rig.Client.PostAsync(BrowserSessionEndpoints.LogoutPath, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["csrf"] = await rig.CsrfTokenAsync(),
        }));
        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        var location = signedOut.Headers.Location!;
        Assert.StartsWith($"{ProviderOrigin}/logout?", location.ToString(), StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("id-1", query["id_token_hint"]);
        Assert.Equal($"{WebOrigin}{BrowserSessionEndpoints.SignedOutPage}?reason=signed-out", query["post_logout_redirect_uri"]);
        Assert.Contains(rig.Provider.Requests, request => request.ContainsKey("token_type_hint") && request["token"] == "refresh-1");

        Assert.Equal(HttpStatusCode.Unauthorized, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
    }

    [Fact]
    public async Task SignOut_WhenTheProviderRefusesTheRevocation_StillSignsOut_AndSaysTheTokenWasNotRevoked()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();
        rig.Provider.RevokeAnswer = HttpStatusCode.ServiceUnavailable;

        var signedOut = await rig.Client.PostAsync(BrowserSessionEndpoints.LogoutPath, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["csrf"] = await rig.CsrfTokenAsync(),
        }));

        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        Assert.StartsWith($"{ProviderOrigin}/logout?", signedOut.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Contains("The refresh token could not be revoked at sign-out", rig.Warnings.Messages);
        Assert.Equal(HttpStatusCode.Unauthorized, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
    }

    [Fact]
    public async Task SignOut_WhenTheProvidersAddressesCannotBeRead_SignsOutHere_AndSaysTheProvidersSessionWasLeftOpen()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();
        var csrf = await rig.CsrfTokenAsync();
        rig.Configuration.Unreachable = true;

        var signedOut = await rig.Client.PostAsync(BrowserSessionEndpoints.LogoutPath, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["csrf"] = csrf,
        }));

        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        Assert.Equal($"{BrowserSessionEndpoints.SignedOutPage}?reason=signed-out", signedOut.Headers.Location!.ToString());
        Assert.Contains("The provider's sign-out address could not be read, so its own session was left open", rig.Warnings.Messages);
    }

    [Fact]
    public async Task SignOut_AnswersAFetchWithWhereToGo_SoThePageNavigatesItself()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, BrowserSessionEndpoints.LogoutPath)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["reason"] = "idle" }),
        };
        request.Headers.Add(BrowserSessionEndpoints.CsrfHeader, await rig.CsrfTokenAsync());
        request.Headers.Accept.ParseAdd("application/json");
        var response = await rig.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var location = (await response.Content.ReadFromJsonAsync<SignOutResponse>())!.Location;
        Assert.StartsWith($"{ProviderOrigin}/logout?", location, StringComparison.Ordinal);
        Assert.Equal($"{WebOrigin}{BrowserSessionEndpoints.SignedOutPage}?reason=idle", QueryHelpers.ParseQuery(new Uri(location).Query)["post_logout_redirect_uri"]);
    }

    [Fact]
    public async Task AnEndedSession_SaysWhy_OnTheSessionCheckToo()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        rig.Clock.Advance(TimeSpan.FromMinutes(31));
        var response = await rig.Client.GetAsync(BrowserSessionEndpoints.SessionPath);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("idle", response.Headers.GetValues(BrowserSessionEndpoints.EndedHeader).Single());
    }

    [Fact]
    public async Task ABearerToken_StillWins_OverACookie()
    {
        await using var rig = new Rig(_fixture);
        await rig.SignInAsync();

        using var request = new HttpRequestMessage(HttpMethod.Get, BrowserSessionEndpoints.SessionPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestJwtIdentity.CreateToken(subject: "someone-else"));
        var session = await (await rig.Client.SendAsync(request)).Content.ReadFromJsonAsync<BrowserSessionResponse>();

        Assert.Equal("someone-else", session!.Subject);
        Assert.Null(session.CsrfToken);
    }

    [Fact]
    public async Task StepUp_PassesOnlyTheConfiguredLevel_AndScopesOnlyFromTheConfiguredSet()
    {
        await using var rig = new Rig(_fixture);

        var stepUp = await rig.Client.GetAsync($"{BrowserSessionEndpoints.LoginPath}?acr_values={Uri.EscapeDataString(TestJwtIdentity.StepUpAcrValues)}");
        Assert.Equal(TestJwtIdentity.StepUpAcrValues, QueryHelpers.ParseQuery(stepUp.Headers.Location!.Query)["acr_values"]);

        var other = await rig.Client.GetAsync($"{BrowserSessionEndpoints.LoginPath}?acr_values=urn:anything");
        Assert.False(QueryHelpers.ParseQuery(other.Headers.Location!.Query).ContainsKey("acr_values"));

        var narrower = await rig.Client.GetAsync($"{BrowserSessionEndpoints.LoginPath}?scope={Uri.EscapeDataString("openid settings:read")}");
        Assert.Equal("openid settings:read", QueryHelpers.ParseQuery(narrower.Headers.Location!.Query)["scope"]);

        Assert.Equal(HttpStatusCode.BadRequest, (await rig.Client.GetAsync($"{BrowserSessionEndpoints.LoginPath}?scope=openid%20admin")).StatusCode);
    }

    [Fact]
    public async Task WithNoSessionClientConfigured_TheRoutesSaySo()
    {
        using var client = _fixture.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(BrowserSessionEndpoints.LoginPath)).StatusCode);
    }

    [Fact]
    public async Task TheStoredRows_HoldNoTokenAndNoVerifier_ThroughSignInARequestARefreshAndSignOut()
    {
        await using var rig = new Rig(_fixture);

        var login = await rig.Client.GetAsync(BrowserSessionEndpoints.LoginPath);
        var state = QueryHelpers.ParseQuery(login.Headers.Location!.Query)["state"].ToString();
        var signInRow = await StoredValueAsync(state);
        var callback = await rig.Client.GetAsync($"{BrowserSessionEndpoints.CallbackPath}?code=the-code&state={Uri.EscapeDataString(state)}");
        var cookie = SessionCookie(callback);
        var verifier = Assert.Single(rig.Provider.Requests, request => request["grant_type"] == "authorization_code")["code_verifier"];
        AssertHoldsNone(signInRow, verifier, "CodeVerifier");
        Assert.Null(await StoredValueAsync(state));
        AssertHoldsNone(await StoredValueAsync(cookie), rig.Provider.LastAccessToken!, "refresh-1", "AccessToken");

        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);

        rig.Clock.Advance(TimeSpan.FromMinutes(4.5));
        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
        Assert.Equal(2, rig.Provider.Issued);
        AssertHoldsNone(await StoredValueAsync(cookie), rig.Provider.LastAccessToken!, "refresh-2", "AccessToken");

        using var signOut = new HttpRequestMessage(HttpMethod.Post, BrowserSessionEndpoints.LogoutPath) { Content = new FormUrlEncodedContent(new Dictionary<string, string>()) };
        signOut.Headers.Add(BrowserSessionEndpoints.CsrfHeader, await rig.CsrfTokenAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await rig.Client.SendAsync(signOut)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
    }

    [Fact]
    public async Task APlainSessionLeftByTheBuildBefore_IsNoSession_IsRemoved_AndThePersonSignsInAgain()
    {
        await using var rig = new Rig(_fixture);
        var cookie = SessionCookie(await rig.SignInAsync());
        var plain = JsonSerializer.SerializeToUtf8Bytes(new BrowserSessionRecord
        {
            AccessToken = rig.Provider.LastAccessToken,
            RefreshToken = "refresh-1",
            IdToken = "id-1",
            CsrfToken = "csrf",
            AccessTokenExpiresAt = rig.Clock.GetUtcNow().AddMinutes(5),
            CreatedAt = rig.Clock.GetUtcNow(),
            LastSeenAt = rig.Clock.GetUtcNow(),
        });
        await using (var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString))
        await using (var command = dataSource.CreateCommand($"UPDATE public.{BrowserSessionStore.TableName} SET value = @value WHERE id LIKE '%' || @hash"))
        {
            command.Parameters.AddWithValue("value", plain);
            command.Parameters.AddWithValue("hash", Hash(cookie));
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
        Assert.Null(await StoredValueAsync(cookie));

        await rig.SignInAsync();
        Assert.Equal(HttpStatusCode.OK, (await rig.Client.GetAsync("/api/v1/settings/appearance")).StatusCode);
    }

    [Fact]
    public async Task WhileTheKeyRingsVaultCannotBeReached_ARequestWithASession_Answers503WithRetryAfter_AndTheSessionIsKept()
    {
        var vault = new StandInVault();
        var ring = Directory.CreateTempSubdirectory("session-key-ring-");
        try
        {
            string cookie;
            string accessToken;
            using (var before = vault.Replica(ring))
            await using (var first = new Rig(_fixture, keyRing: before))
            {
                cookie = SessionCookie(await first.SignInAsync());
                accessToken = first.Provider.LastAccessToken!;
            }

            vault.Down = true;
            using var restarted = vault.Replica(ring);
            await using var second = new Rig(_fixture, keyRing: restarted);
            using var browser = second.NewBrowserWithoutCookieJar();

            using var response = await browser.SendAsync(WithSessionCookie(cookie));

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(TimeSpan.FromSeconds(30), response.Headers.RetryAfter?.Delta);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("Try again shortly", body, StringComparison.Ordinal);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.Contains(second.Warnings.Messages, message => message.Contains("The session key ring could not be used", StringComparison.Ordinal));
            Assert.NotEmpty(second.Warnings.Exceptions);
            foreach (var secret in new[] { accessToken, cookie, ClientSecret })
            {
                Assert.DoesNotContain(secret, body, StringComparison.Ordinal);
                Assert.DoesNotContain(second.Warnings.Messages, message => message.Contains(secret, StringComparison.Ordinal));
                Assert.DoesNotContain(second.Warnings.Exceptions, exception => exception.Contains(secret, StringComparison.Ordinal));
            }

            vault.Down = false;
            using var recovered = await browser.SendAsync(WithSessionCookie(cookie));
            Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        }
        finally
        {
            ring.Delete(recursive: true);
        }
    }

    private static HttpRequestMessage WithSessionCookie(string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/settings/appearance");
        request.Headers.Add("Cookie", $"{BrowserSessionCookies.Session}={cookie}");
        return request;
    }

    private static string SessionCookie(HttpResponseMessage callback) =>
        Assert.Single(callback.Headers.GetValues("Set-Cookie"), value => value.StartsWith(BrowserSessionCookies.Session + "=", StringComparison.Ordinal))
            .Split(';')[0][(BrowserSessionCookies.Session.Length + 1)..];

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret)));

    private async Task<byte[]?> StoredValueAsync(string secret)
    {
        await using var dataSource = NpgsqlDataSource.Create(_fixture.ConnectionString);
        await using var command = dataSource.CreateCommand($"SELECT value FROM public.{BrowserSessionStore.TableName} WHERE id LIKE '%' || @hash");
        command.Parameters.AddWithValue("hash", Hash(secret));
        return await command.ExecuteScalarAsync() as byte[];
    }

    private static void AssertHoldsNone(byte[]? stored, params string[] secrets)
    {
        Assert.NotNull(stored);
        var text = System.Text.Encoding.UTF8.GetString(stored);
        foreach (var secret in secrets)
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
    }

    private sealed class Rig : IAsyncDisposable
    {
        private readonly WebApplicationFactory<IApiMarker> _factory;

        public Rig(ApiTestFixture fixture, int idleMinutes = 30, TestKeyRing? keyRing = null)
        {
            Provider = new StubTokenEndpoint();
            _factory = fixture.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Identity:Session:ClientId"] = "starterapp-session",
                    ["Identity:Session:ClientSecret"] = ClientSecret,
                    ["Identity:Session:WebOrigin"] = WebOrigin,
                    ["Identity:Session:Scope"] = "openid " + TestJwtIdentity.DefaultScopes,
                    ["Identity:Session:IdleMinutes"] = idleMinutes.ToString(CultureInfo.InvariantCulture),
                }));
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<TimeProvider>(Clock);
                    services.AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory>(new Microsoft.Extensions.Logging.LoggerFactory([Warnings]));
                    services.AddHttpClient(IdentityProviderClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Provider);
                    services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                        options.ConfigurationManager = Configuration);
                    if (keyRing is not null)
                        services.AddSingleton(provider => keyRing.Store(
                            provider.GetRequiredKeyedService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>(BrowserSessionStore.CacheServiceKey),
                            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<BrowserSessionStore>>()));
                });
            });
            Client = NewBrowser();
        }

        public ManualClock Clock { get; } = new(DateTimeOffset.UtcNow);

        public StubTokenEndpoint Provider { get; }

        public FixedConfiguration Configuration { get; } = new(Discovery());

        public CapturedWarnings Warnings { get; } = new();

        public IServiceProvider Services => _factory.Services;

        public HttpClient Client { get; }

        public HttpClient NewBrowser() =>
            _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

        public HttpClient NewBrowserWithoutCookieJar() =>
            _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost"), HandleCookies = false });

        public async Task<HttpResponseMessage> SignInAsync(string returnTo = "/")
        {
            var login = await Client.GetAsync($"{BrowserSessionEndpoints.LoginPath}?returnTo={Uri.EscapeDataString(returnTo)}");
            var state = QueryHelpers.ParseQuery(login.Headers.Location!.Query)["state"].ToString();
            var callback = await Client.GetAsync($"{BrowserSessionEndpoints.CallbackPath}?code=the-code&state={Uri.EscapeDataString(state)}");
            Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
            return callback;
        }

        public async Task<string> CsrfTokenAsync()
        {
            var session = await Client.GetFromJsonAsync<BrowserSessionResponse>(BrowserSessionEndpoints.SessionPath);
            return session!.CsrfToken!;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _factory.DisposeAsync();
        }

        private static OpenIdConnectConfiguration Discovery()
        {
            var configuration = new OpenIdConnectConfiguration
            {
                Issuer = TestJwtIdentity.Issuer,
                AuthorizationEndpoint = $"{ProviderOrigin}/authorize",
                TokenEndpoint = $"{ProviderOrigin}/token",
                EndSessionEndpoint = $"{ProviderOrigin}/logout",
            };
            configuration.AdditionalData["revocation_endpoint"] = $"{ProviderOrigin}/revoke";
            configuration.SigningKeys.Add(TestJwtIdentity.SigningKey);
            return configuration;
        }
    }

    private sealed class CapturedWarnings : Microsoft.Extensions.Logging.ILoggerProvider, Microsoft.Extensions.Logging.ILogger
    {
        public List<string> Messages { get; } = [];

        // The whole text of each logged exception, inner ones included: a sink writes that too.
        public List<string> Exceptions { get; } = [];

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel >= Microsoft.Extensions.Logging.LogLevel.Warning;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            lock (Messages)
            {
                Messages.Add(formatter(state, exception));
                if (exception is not null)
                    Exceptions.Add(exception.ToString());
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class FixedConfiguration : IConfigurationManager<OpenIdConnectConfiguration>
    {
        private readonly OpenIdConnectConfiguration _configuration;

        public FixedConfiguration(OpenIdConnectConfiguration configuration)
        {
            _configuration = configuration;
        }

        public bool Unreachable { get; set; }

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel) => Unreachable
            ? throw new InvalidOperationException("IDX20803: Unable to obtain configuration.")
            : Task.FromResult(_configuration);

        public void RequestRefresh()
        {
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualClock(DateTimeOffset now)
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class StubTokenEndpoint : HttpMessageHandler
    {
        private readonly TaskCompletionSource _refreshArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly HashSet<string> _spentRefreshTokens = [];
        private int _issued;
        private int _refreshes;

        public List<Dictionary<string, string>> Requests { get; } = [];

        public List<string> Authorizations { get; } = [];

        public string? LastAccessToken { get; private set; }

        public int Issued => _issued;

        public bool RefuseRefresh { get; set; }

        public HttpStatusCode RevokeAnswer { get; set; } = HttpStatusCode.OK;

        public (HttpStatusCode Status, string Body)? RefreshAnswer { get; set; }

        public (HttpStatusCode Status, string Body)? CodeAnswer { get; set; }

        public Exception? RefreshThrows { get; set; }

        public bool RefreshTokensAreSingleUse { get; set; }

        public Func<Task>? BeforeRefreshAnswer { get; set; }

        public int Refreshes => _refreshes;

        public Task RefreshArrived => _refreshArrived.Task;

        public TaskCompletionSource HoldRefreshes()
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            BeforeRefreshAnswer = () => release.Task;
            return release;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken))
                .ToDictionary(pair => pair.Key, pair => pair.Value.ToString());
            lock (Requests)
            {
                Requests.Add(form);
                Authorizations.Add(request.Headers.Authorization?.ToString() ?? string.Empty);
            }

            if (request.RequestUri!.AbsolutePath == "/revoke")
                return new HttpResponseMessage(RevokeAnswer);

            if (form["grant_type"] == "refresh_token")
            {
                Interlocked.Increment(ref _refreshes);
                _refreshArrived.TrySetResult();
                if (BeforeRefreshAnswer is { } before)
                    await before();
                bool spent;
                lock (_spentRefreshTokens)
                    spent = !_spentRefreshTokens.Add(form["refresh_token"]) && RefreshTokensAreSingleUse;
                if (spent)
                    return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
            }

            if (form["grant_type"] == "refresh_token" && RefuseRefresh)
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };

            if (form["grant_type"] == "refresh_token" && RefreshThrows is { } thrown)
                throw thrown;

            if (form["grant_type"] == "authorization_code" && CodeAnswer is { } codeAnswer)
                return new HttpResponseMessage(codeAnswer.Status) { Content = new StringContent(codeAnswer.Body, System.Text.Encoding.UTF8, "application/json") };

            if (form["grant_type"] == "refresh_token" && RefreshAnswer is { } answer)
                return new HttpResponseMessage(answer.Status) { Content = new StringContent(answer.Body, System.Text.Encoding.UTF8, "application/json") };

            var issued = Interlocked.Increment(ref _issued);
            LastAccessToken = TestJwtIdentity.CreateToken();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new Dictionary<string, object>
                {
                    ["access_token"] = LastAccessToken,
                    ["refresh_token"] = issued == 1 ? "refresh-1" : $"refresh-{issued}",
                    ["id_token"] = "id-1",
                    ["token_type"] = "Bearer",
                    ["expires_in"] = 300,
                }),
            };
        }
    }
}
