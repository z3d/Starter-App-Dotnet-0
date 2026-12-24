using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace StarterApp.Application.Infrastructure.HealthChecks;

// The health check service runs the registered checks together, so a check that takes a pooled connection waits here for its turn.
public sealed class DatabaseCheckTurn : IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);

    public IHealthCheck InTurn(IHealthCheck check) => new Waiting(_turn, check);

    public void Dispose() => _turn.Dispose();

    private sealed class Waiting(SemaphoreSlim turn, IHealthCheck check) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            await turn.WaitAsync(cancellationToken);
            try
            {
                return await check.CheckHealthAsync(context, cancellationToken);
            }
            finally
            {
                turn.Release();
            }
        }
    }
}
