using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace StarterApp.Application.Infrastructure;

// Every anonymous endpoint lives here. Probes also skip the rate limiter: kubelet probes come from the node IP, and a 429 could restart a healthy pod.
public static class ProbeEndpoints
{
    public static IEndpointRouteBuilder MapProbeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health/liveness", (TimeProvider timeProvider) => Results.Ok(new
        {
            status = "alive",
            timestampUtc = timeProvider.GetUtcNow(),
        })).AllowAnonymous().DisableRateLimiting();

        app.MapHealthChecks("/health/readiness", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = WriteReadinessResponseAsync,
        }).AllowAnonymous().DisableRateLimiting();

        return app;
    }

    public const string BuildHeader = "X-Build";

    private static Task WriteReadinessResponseAsync(HttpContext context, HealthReport report)
    {
        context.Response.Headers[BuildHeader] = context.RequestServices.GetRequiredService<IConfiguration>()["BUILD"] ?? "dev";
        return context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            totalDurationMs = (long)report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                durationMs = (long)entry.Value.Duration.TotalMilliseconds,
            }),
        });
    }
}
