using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using StarterApp.Application.Infrastructure.Identity.Session;

namespace StarterApp.Application.Infrastructure.HealthChecks;

public sealed class BrowserSessionCleanupHealthCheck : IHealthCheck
{
    private const string ProbeKey = "health-probe:browser-session-cleanup";
    public static readonly TimeSpan Overdue = TimeSpan.FromHours(1);

    private readonly IDistributedCache _cache;
    private readonly NpgsqlDataSource _dataSource;
    private readonly TimeProvider _timeProvider;

    public BrowserSessionCleanupHealthCheck(
        [FromKeyedServices(BrowserSessionStore.CacheServiceKey)] IDistributedCache cache,
        NpgsqlDataSource dataSource,
        TimeProvider timeProvider)
    {
        _cache = cache;
        _dataSource = dataSource;
        _timeProvider = timeProvider;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        // Any read starts the package's cleanup once it is due, so a process with no browser traffic still runs it.
        await _cache.GetAsync(ProbeKey, cancellationToken);

        await using var command = _dataSource.CreateCommand(
            $"SELECT count(*) FROM public.{BrowserSessionStore.TableName} WHERE expiresattime < @cutoff");
        command.Parameters.AddWithValue("cutoff", _timeProvider.GetUtcNow() - Overdue);
        var overdue = (long)(await command.ExecuteScalarAsync(cancellationToken))!;

        return overdue == 0
            ? HealthCheckResult.Healthy("No browser session is past its expiry by more than the cleanup allows")
            : HealthCheckResult.Degraded(
                $"{overdue} browser sessions expired more than {Overdue.TotalMinutes:0} minutes ago are still in {BrowserSessionStore.TableName}: the cleanup of expired sessions is failing");
    }
}
