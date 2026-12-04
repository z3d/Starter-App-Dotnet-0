using System.Net;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;

namespace StarterApp.Functions;

// Liveness for a probe that restarts the worker (an App Service health check): it checks nothing, so a Service Bus fault never restarts a running worker.
public sealed class AliveFunction
{
    public const string Route = "alive";

    [Function(nameof(AliveFunction))]
    public static HttpResponseData Run(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = Route)] HttpRequestData request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.CreateResponse(HttpStatusCode.OK);
    }
}
