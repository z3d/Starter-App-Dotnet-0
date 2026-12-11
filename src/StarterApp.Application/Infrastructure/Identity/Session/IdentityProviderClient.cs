using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace StarterApp.Application.Infrastructure.Identity.Session;

public sealed class IdentityProviderClient
{
    public const string HttpClientName = "identity-provider";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<JwtBearerOptions> _bearerOptions;
    private readonly IdentityIssuers _issuers;

    public IdentityProviderClient(
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<JwtBearerOptions> bearerOptions,
        IdentityIssuers issuers)
    {
        _httpClientFactory = httpClientFactory;
        _bearerOptions = bearerOptions;
        _issuers = issuers;
    }

    public Task<OpenIdConnectConfiguration> ConfigurationAsync(CancellationToken cancellationToken) =>
        ConfigurationAsync(_issuers.Default, cancellationToken);

    // The issuer's own bearer scheme fetched and caches its discovery document; the session uses the same copy.
    public async Task<OpenIdConnectConfiguration> ConfigurationAsync(IdentityIssuer issuer, CancellationToken cancellationToken)
    {
        var manager = _bearerOptions.Get(issuer.SchemeName).ConfigurationManager
            ?? throw new InvalidOperationException("The bearer handler has no configuration manager, so the identity provider's endpoints are unknown.");
        return await manager.GetConfigurationAsync(cancellationToken);
    }

    public Task<IdentityProviderTokens> ExchangeCodeAsync(string code, string codeVerifier, Uri redirectUri, CancellationToken cancellationToken) =>
        ExchangeCodeAsync(_issuers.Default, code, codeVerifier, redirectUri, cancellationToken);

    public Task<IdentityProviderTokens> ExchangeCodeAsync(IdentityIssuer issuer, string code, string codeVerifier, Uri redirectUri, CancellationToken cancellationToken) =>
        RequestTokensAsync(issuer, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = codeVerifier,
            ["redirect_uri"] = redirectUri.ToString(),
        }, cancellationToken);

    public Task<IdentityProviderTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        RefreshAsync(_issuers.Default, refreshToken, cancellationToken);

    public Task<IdentityProviderTokens> RefreshAsync(IdentityIssuer issuer, string refreshToken, CancellationToken cancellationToken) =>
        RequestTokensAsync(issuer, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        }, cancellationToken);

    public Task RevokeAsync(string refreshToken, CancellationToken cancellationToken) =>
        RevokeAsync(_issuers.Default, refreshToken, cancellationToken);

    public async Task RevokeAsync(IdentityIssuer issuer, string refreshToken, CancellationToken cancellationToken)
    {
        var configuration = await ConfigurationAsync(issuer, cancellationToken);
        if (configuration.AdditionalData.TryGetValue("revocation_endpoint", out var endpoint) && endpoint is string address)
        {
            using var response = await SendAsync(issuer, address, new Dictionary<string, string>
            {
                ["token"] = refreshToken,
                ["token_type_hint"] = "refresh_token",
            }, cancellationToken);
        }
    }

    private async Task<IdentityProviderTokens> RequestTokensAsync(IdentityIssuer issuer, Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        var configuration = await ConfigurationAsync(issuer, cancellationToken);
        using var response = await SendAsync(issuer, configuration.TokenEndpoint, form, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new IdentityProviderRefusedException(GrantIsInvalid(response.StatusCode, body), $"The identity provider's token endpoint answered {(int)response.StatusCode}.");
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        return new IdentityProviderTokens(
            root.GetProperty("access_token").GetString()!,
            root.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null,
            root.TryGetProperty("id_token", out var id) ? id.GetString() : null,
            root.TryGetProperty("expires_in", out var expiresIn) ? expiresIn.GetInt32() : 300);
    }

    // A timeout, an open circuit and a malformed answer are failures too; only the request's own cancellation is not.
    internal static bool Failed(Exception exception, CancellationToken cancellationToken) =>
        exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested;

    // Only invalid_grant says the grant itself is spent (RFC 6749 section 5.2); a 429 or an invalid_client says nothing about the session.
    private static bool GrantIsInvalid(HttpStatusCode status, string body)
    {
        if (status != HttpStatusCode.BadRequest)
            return false;

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.String
                && error.GetString() == "invalid_grant";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(IdentityIssuer issuer, string address, Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        var session = issuer.Session;
        form["client_id"] = session.ClientId!;
        using var request = new HttpRequestMessage(HttpMethod.Post, BackChannel(issuer, address)) { Content = new FormUrlEncodedContent(form) };
        if (!string.IsNullOrEmpty(session.ClientSecret))
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(
                System.Text.Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(session.ClientId!)}:{Uri.EscapeDataString(session.ClientSecret)}")));
        return await _httpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
    }

    // Discovery fetched over an internal hostname still names the public one, which the API may not be able to reach.
    private static string BackChannel(IdentityIssuer issuer, string address)
    {
        var metadata = issuer.Options.MetadataAddress;
        if (string.IsNullOrWhiteSpace(metadata))
            return address;
        var internalOrigin = new Uri(metadata);
        return new UriBuilder(address) { Scheme = internalOrigin.Scheme, Host = internalOrigin.Host, Port = internalOrigin.Port }.Uri.ToString();
    }
}
