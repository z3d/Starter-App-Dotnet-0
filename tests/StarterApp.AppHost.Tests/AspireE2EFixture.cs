using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace StarterApp.AppHost.Tests;

// One distributed-app boot for the whole E2E collection. Booting per test multiplied the
// documented Service Bus emulator flake surface by the number of facts (the watch-item in
// docs/ARCHITECTURE_REVIEW.md) and paid ~4 cold starts of pure overhead; isolation between
// facts is already structural — every test correlates by its own ids (GUID emails, order ids,
// correlation ids), never by global state.
public class AspireE2EFixture : IAsyncLifetime
{
    public DistributedApplication App { get; private set; } = null!;

    // StartAsync returns before the slow resources are usable. The fixture gates every fact on
    // the API's readiness probe (which transitively proves the migrator and the Service Bus
    // emulator — the documented flake source). The Functions container is deliberately NOT part
    // of that gate: its image is rebuilt in-container whenever the source changes, which can
    // dwarf every other boot cost, and most facts never touch it. Facts that do consume the
    // subscriber container must await EnsureFunctionsReadyAsync() instead.
    private static readonly TimeSpan BootTimeout = TimeSpan.FromMinutes(12);
    private static readonly TimeSpan ApiBootTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FunctionsBootTimeout = TimeSpan.FromMinutes(10);

    private Task? _functionsReady;

    public async ValueTask InitializeAsync()
    {
        // One fact in the collection without [AspireFact] builds this fixture, so a plain `dotnet test` would boot the rig.
        if (!AspireFactAttribute.Enabled)
            return;

        var appHost = await DistributedApplicationTestingBuilder
            .CreateAsync<Projects.StarterApp_AppHost>(["--EndToEnd:TimersOff=true", .. AppHostSettings]);
        App = await appHost.BuildAsync();

        var boot = BootAsync();
        try
        {
            await boot.WaitAsync(BootTimeout);
        }
        catch (TimeoutException) when (!boot.IsCompleted)
        {
            // A resource that never starts can hold StartAsync itself, which has no limit of its own.
            throw new TimeoutException($"The distributed app did not start and answer on the API's readiness probe within {BootTimeout}.\nEvery resource in the stack:\n" + DescribeResources());
        }
    }

    protected virtual IReadOnlyList<string> AppHostSettings => [];

    private async Task BootAsync()
    {
        await App.StartAsync();
        using var apiClient = CreateAnonymousApiClient();
        await WaitForHttpOkAsync(apiClient, "/health/readiness", "api", ApiBootTimeout, ApiIsHealthy);
    }

    // Lazy and cached: only the facts that depend on the subscriber container pay for its
    // in-container image build + boot, and they pay once per collection.
    public Task EnsureFunctionsReadyAsync() => _functionsReady ??= WaitForFunctionsAsync();

    private async Task WaitForFunctionsAsync()
    {
        using var functionsClient = App.CreateHttpClient("functions");
        await WaitForHttpOkAsync(functionsClient, "/api/health/readiness", "functions", FunctionsBootTimeout, WorkerIsHealthy);
        await WaitForHttpOkAsync(functionsClient, "/api/health/liveness", "functions", FunctionsBootTimeout);
    }

    // Readiness answers 200 while Service Bus or the archive is down, so the wait reads the body: the facts need them up.
    private static bool ApiIsHealthy(JsonElement body) => body.GetProperty("status").GetString() == "Healthy";

    private static bool WorkerIsHealthy(JsonElement body) => body.EnumerateObject().All(check => check.Value.GetString() == "healthy");

    private async Task WaitForHttpOkAsync(HttpClient client, string path, string resourceName, TimeSpan timeout, Func<JsonElement, bool>? bodyIsHealthy = null)
    {
        var stopwatch = Stopwatch.StartNew();
        string lastOutcome = "no response yet";

        while (stopwatch.Elapsed < timeout)
        {
            try
            {
                using var attempt = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var response = await client.GetAsync(path, attempt.Token);
                if (response.IsSuccessStatusCode && bodyIsHealthy is null)
                    return;

                var body = await response.Content.ReadAsStringAsync(attempt.Token);
                if (response.IsSuccessStatusCode)
                {
                    using var json = JsonDocument.Parse(body);
                    if (bodyIsHealthy!(json.RootElement))
                        return;
                }

                lastOutcome = $"HTTP {(int)response.StatusCode} {body}";
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
            {
                lastOutcome = ex.GetType().Name;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        throw new TimeoutException(
            $"Resource '{resourceName}' did not answer 2xx on '{path}' within {timeout} (last outcome: {lastOutcome}).\n" +
            "Every resource in the stack:\n" + DescribeResources());
    }

    // The resource that never became ready is often not the one being waited on, so the timeout names them all.
    internal string DescribeResources() => Describe(App, LogOf);

    internal static string Describe(DistributedApplication app, Func<IResource, IEnumerable<string>> logOf)
    {
        var notifications = app.Services.GetRequiredService<ResourceNotificationService>();
        var lines = app.Services.GetRequiredService<DistributedApplicationModel>().Resources
            .OrderBy(resource => resource.Name, StringComparer.Ordinal)
            .Select(resource =>
            {
                if (!notifications.TryGetCurrentState(resource.Name, out var current))
                    return $"  {resource.Name}: no state reported";
                var snapshot = current.Snapshot;
                var health = snapshot.HealthStatus is { } status ? $", health {status}" : string.Empty;
                var exit = snapshot.ExitCode is { } code ? $", exit code {code}" : string.Empty;
                return $"  {resource.Name}: {snapshot.State?.Text ?? "unknown"}{health}{exit}";
            });
        var ended = app.Services.GetRequiredService<DistributedApplicationModel>().Resources
            .Where(resource => notifications.TryGetCurrentState(resource.Name, out var current)
                && (current.Snapshot.ExitCode is not (null or 0) || current.Snapshot.State?.Text == KnownResourceStates.FailedToStart));
        return string.Join("\n", lines) + string.Concat(ended.Select(resource => LastLines(resource, logOf)));
    }

    // A project's output is in no container's log, so on a CI runner this is the only place that says why it ended.
    private static string LastLines(IResource resource, Func<IResource, IEnumerable<string>> logOf)
    {
        try
        {
            var logged = logOf(resource).TakeLast(40).ToList();
            return logged.Count == 0 ? $"\nNothing was logged by {resource.Name}." : $"\nThe last lines of {resource.Name}:\n{string.Join("\n", logged)}";
        }
        catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException)
        {
            return $"\nThe log of {resource.Name} could not be read: {ex.Message}";
        }
    }

    // By the resource and not its name: the log is kept under the name of the running instance, and asked for by the other it is empty.
    private IEnumerable<string> LogOf(IResource resource) =>
        App.Services.GetRequiredService<ResourceLoggerService>().GetAllAsync(resource).ToBlockingEnumerable().SelectMany(batch => batch).Select(line => line.Content);

    public async ValueTask DisposeAsync()
    {
        if (App is not null)
            await App.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    // No bearer token: orchestrator probes (Docker, Kubernetes) carry none, so health
    // endpoints must be verifiable anonymously — an authenticated-only client would mask a
    // regression that accidentally puts authentication in front of readiness/liveness.
    public HttpClient CreateAnonymousApiClient() => App.CreateHttpClient("api");

    // Authenticated client: every request rides a real access token minted by the dev Keycloak
    // realm (client-credentials grant against the committed starterapp-dev client), so E2E facts
    // exercise the same discovery -> JWKS -> asymmetric-verify path as production. The handler
    // caches the token and re-mints near expiry because a full E2E run can outlive one token.
    public HttpClient CreateApiClient()
    {
        // Target the https endpoint directly with redirect-following OFF: HttpClientHandler
        // strips the Authorization header when it follows a redirect, so riding the
        // UseHttpsRedirection 307 from the http endpoint silently de-authenticates every
        // request (the old header-identity model survived redirects; bearer tokens don't).
        // The dev certificate is accepted because this client only ever talks to the local rig.
        return new HttpClient(new KeycloakTokenHandler(App)
        {
            InnerHandler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            }
        })
        {
            BaseAddress = App.GetEndpoint("api", "https")
        };
    }

    private sealed class KeycloakTokenHandler(DistributedApplication app) : DelegatingHandler
    {
        private readonly SemaphoreSlim _refreshLock = new(1, 1);
        private string? _token;
        private DateTimeOffset _refreshAfter = DateTimeOffset.MinValue;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetTokenAsync(cancellationToken));
            var response = await base.SendAsync(request, cancellationToken);

            // A 401 here means the API rejected a token this fixture just minted — fail with the
            // bearer handler's reason (WWW-Authenticate) instead of a bare status code.
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                throw new InvalidOperationException(
                    $"API rejected a fixture-minted token: {string.Join(" | ", response.Headers.WwwAuthenticate)}");

            return response;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _refreshLock.Dispose();
            base.Dispose(disposing);
        }

        private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
        {
            if (_token is not null && DateTimeOffset.UtcNow < _refreshAfter)
                return _token;

            await _refreshLock.WaitAsync(cancellationToken);
            try
            {
                if (_token is not null && DateTimeOffset.UtcNow < _refreshAfter)
                    return _token;

                using var keycloak = app.CreateHttpClient("keycloak", "http");
                using var response = await keycloak.PostAsync(
                    "/realms/starterapp/protocol/openid-connect/token",
                    new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["grant_type"] = "client_credentials",
                        ["client_id"] = "starterapp-dev",
                        ["client_secret"] = "local-dev-client-secret-not-a-secret",
                        // The resource scopes are optional client scopes so callers (and the web app's
                        // walkthrough) choose what a token carries; request the full set here.
                        ["scope"] = "customers:read customers:write orders:read orders:write products:read products:write settings:read settings:write"
                    }),
                    cancellationToken);
                response.EnsureSuccessStatusCode();

                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                _token = json.RootElement.GetProperty("access_token").GetString()
                    ?? throw new InvalidOperationException("Keycloak token response carried no access_token.");
                var expiresInSeconds = json.RootElement.GetProperty("expires_in").GetInt32();
                _refreshAfter = DateTimeOffset.UtcNow.AddSeconds(Math.Max(expiresInSeconds - 60, 30));
                return _token;
            }
            finally
            {
                _refreshLock.Release();
            }
        }
    }
}

[CollectionDefinition("Aspire E2E")]
public sealed class AspireE2ECollection : ICollectionFixture<AspireE2EFixture>;
