using Anthropic.Models.Messages;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using StarterApp.Application.Infrastructure.Assistant;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Tests.Infrastructure.Outbound;

// The API's outbound clients as Program.cs registers them, with only each client's primary handler and the clock swapped.
public sealed class OutboundHost : IAsyncDisposable
{
    public static readonly Uri TokenEndpoint = new("https://identity.test/realms/starter/protocol/openid-connect/token");

    // OutboundClientConventionTests fails while a declared HttpClientName is missing here.
    public static readonly IReadOnlyDictionary<string, Func<OutboundHost, CancellationToken, Task>> Clients =
        new Dictionary<string, Func<OutboundHost, CancellationToken, Task>>(StringComparer.Ordinal)
        {
            [IdentityProviderClient.HttpClientName] = (host, token) => host.IdentityProviderClient.RefreshAsync("refresh-token", token),
            [ClaudeAssistantModel.HttpClientName] = (host, token) => host.Assistant.CreateAsync(AModelTurn(), token),
        };

    private readonly ServiceProvider _services;
    private readonly CancellationTokenSource _ending = new();
    private readonly Dictionary<string, ScriptedEndpoint> _endpoints = new(StringComparer.Ordinal);

    public OutboundHost()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:database"] = "Host=localhost;Database=outbound;Username=postgres;Password=postgres",
            ["Identity:Authority"] = "https://identity.test/realms/starter",
            ["Identity:Audience"] = "starterapp-api",
            ["Identity:Session:ClientId"] = "starterapp-session",
            ["Identity:Session:ClientSecret"] = "session-secret",
            ["Identity:Session:WebOrigin"] = "https://web.test/",
            ["Identity:Session:Scope"] = "openid",
            ["Assistant:Enabled"] = "true",
            ["Assistant:ApiKey"] = "test-model-key",
            ["Assistant:Model"] = "test-model-id",
        });

        // The calls in src/StarterApp.Api/Program.cs that register outbound clients and their handlers, in its order.
        builder.AddServiceDefaults();
        builder.AddApplication(builder.Configuration.GetConnectionString("database")!);
        builder.Services.AddJwtIdentity(builder.Configuration, builder.Environment);

        builder.Services.RemoveAll<TimeProvider>();
        builder.Services.AddSingleton<TimeProvider>(Clock);
        foreach (var name in Clients.Keys)
        {
            var endpoint = new ScriptedEndpoint(Clock, _ending.Token);
            _endpoints[name] = endpoint;
            builder.Services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => endpoint);
        }
        builder.Services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                new OpenIdConnectConfiguration { TokenEndpoint = TokenEndpoint.ToString() }));

        _services = builder.Services.BuildServiceProvider();
    }

    public WatchedClock Clock { get; } = new();

    public CancellationToken Ending => _ending.Token;

    public IdentityProviderClient IdentityProviderClient => _services.GetRequiredService<IdentityProviderClient>();

    public IAssistantModel Assistant => _services.GetRequiredService<IAssistantModel>();

    public ScriptedEndpoint Endpoint(string client) => _endpoints[client];

    public Task Send(string client) => Clients[client](this, Ending);

    public Task<HttpResponseMessage> Post(string client, CancellationToken? token = null) =>
        _services.GetRequiredService<IHttpClientFactory>().CreateClient(client)
            .PostAsync(new Uri("https://outbound.test/"), new StringContent("{}"), token ?? Ending);

    public static MessageCreateParams AModelTurn() => new()
    {
        Model = "test-model-id",
        MaxTokens = 16,
        Messages = [new UserMessageParam { Content = "hello" }],
    };

    public async ValueTask DisposeAsync()
    {
        await _ending.CancelAsync();
        // Polly waits for a pipeline's unfinished calls on its own clock before disposing it, so the fake clock has to move.
        var disposed = _services.DisposeAsync().AsTask();
        var deadline = DateTime.UtcNow + Waits.Real;
        while (!disposed.IsCompleted && DateTime.UtcNow < deadline)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1);
        }
        if (!disposed.IsCompleted)
            throw new TimeoutException($"The outbound host's services were not disposed within {Waits.Real} in real time.");
        await disposed;
        _ending.Dispose();
    }
}
