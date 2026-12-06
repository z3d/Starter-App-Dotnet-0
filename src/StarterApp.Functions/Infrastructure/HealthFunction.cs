using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace StarterApp.Functions;

// Readiness, for a probe before traffic and for alerts, never for a probe that restarts the worker: that one is LivenessFunction.
public sealed class HealthFunction
{
    public const string Route = "health/readiness";

    private readonly WorkerHealth _health;
    private readonly string _build;
    private readonly ILogger<HealthFunction> _logger;

    public HealthFunction(WorkerHealth health, IConfiguration configuration, ILogger<HealthFunction> logger)
    {
        _health = health;
        _build = configuration["BUILD"] ?? "dev";
        _logger = logger;
    }

    [Function(nameof(HealthFunction))]
    public async Task<HttpResponseData> RunAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Route)] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var checks = await _health.CheckAsync(cancellationToken);
        var healthy = WorkerHealth.IsHealthy(checks);
        if (!healthy)
            _logger.LogError("Worker health check failed: {Checks}", string.Join("; ", checks.Select(check => $"{check.Key}: {check.Value}")));

        var response = request.CreateResponse();
        response.Headers.Add("X-Build", _build);
        await response.WriteAsJsonAsync(checks, cancellationToken);
        // WriteAsJsonAsync sets 200, so the status goes on afterwards.
        response.StatusCode = healthy ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
        return response;
    }
}
