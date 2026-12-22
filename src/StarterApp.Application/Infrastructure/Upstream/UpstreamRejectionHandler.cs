using Polly;

namespace StarterApp.Application.Infrastructure.Upstream;

// Outside the client's resilience handler: its timeout, open breaker, full limiter or a connection still failing after its retries is the outside service not answering.
public sealed class UpstreamRejectionHandler(string service) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await base.SendAsync(request, cancellationToken);
        }
        catch (ExecutionRejectedException rejected)
        {
            throw UpstreamServiceException.NotAnswered(service, rejected);
        }
        catch (HttpRequestException unreachable)
        {
            throw UpstreamServiceException.Unreachable(service, unreachable);
        }
    }
}
