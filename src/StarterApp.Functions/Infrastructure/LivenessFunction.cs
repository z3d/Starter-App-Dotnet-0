using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using StarterApp.ServiceDefaults;

namespace StarterApp.Functions;

// Static in a class that is given nothing: a dependency that cannot be built must not fail the probe that restarts the worker.
public sealed class LivenessFunction
{
    public const string Route = "health/liveness";

    [Function(nameof(LivenessFunction))]
    public static async Task<HttpResponseData> RunAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Route)] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var response = request.CreateResponse();
        await response.WriteAsJsonAsync(new { status = "alive", timestampUtc = DatabasePrecisionTimeProvider.Instance.GetUtcNow() }, cancellationToken);
        return response;
    }
}
