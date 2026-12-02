using Microsoft.Extensions.Http.Resilience;

namespace StarterApp.Application.Infrastructure.Upstream;

public static class OutboundHttpClientExtensions
{
    // ConfigureHttpClientDefaults builds its pipeline before any client has a name, so every client would share that one.
    public static IHttpClientBuilder AddOutboundHttpClient(this IServiceCollection services, string name, Action<HttpStandardResilienceOptions> configure)
    {
        var builder = services.AddHttpClient(name)
            .ConfigureAdditionalHttpMessageHandlers((handlers, _) =>
            {
                foreach (var shared in handlers.OfType<ResilienceHandler>().ToList())
                    handlers.Remove(shared);
            })
            .AddHttpMessageHandler(() => new UpstreamRejectionHandler(name));
        builder.AddStandardResilienceHandler(configure);
        return builder;
    }
}
