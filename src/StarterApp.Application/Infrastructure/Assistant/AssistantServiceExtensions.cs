using Microsoft.Extensions.Http.Resilience;
using StarterApp.Application.Infrastructure.Upstream;

namespace StarterApp.Application.Infrastructure.Assistant;

public static class AssistantServiceExtensions
{
    public static IServiceCollection AddAssistant(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AssistantOptions.SectionName);
        services.AddOptions<AssistantOptions>()
            .Bind(section)
            .Validate(options => options.TurnTimeoutSeconds > 0, "Assistant:TurnTimeoutSeconds must be more than zero.");
        var budget = TimeSpan.FromSeconds((section.Get<AssistantOptions>() ?? new AssistantOptions()).TurnTimeoutSeconds);
        // The model SDK retries a turn itself, on the model's own signals; the pipeline does not retry it again.
        services.AddOutboundHttpClient(ClaudeAssistantModel.HttpClientName, options =>
        {
            options.Retry.DisableForUnsafeHttpMethods();
            options.AttemptTimeout.Timeout = budget;
            options.TotalRequestTimeout.Timeout = budget;
            options.CircuitBreaker.SamplingDuration = 2 * budget;
        });
        services.AddSingleton<IAssistantModel, ClaudeAssistantModel>();
        services.AddSingleton<AssistantCatalogue>();
        return services;
    }
}
