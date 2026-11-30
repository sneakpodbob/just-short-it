using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace JustShortIt.Service.HealthChecks;

/// <summary>
/// Verifies that the SQLite database is reachable and readable.
/// Uses a scoped <see cref="JustShortItDbContext"/> per check execution to avoid
/// holding a connection open between probes.
/// </summary>
public sealed class SqliteHealthCheck : IHealthCheck
{
    private readonly IServiceScopeFactory _scopeFactory;

    public SqliteHealthCheck(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JustShortItDbContext>();
            db.Database.SetCommandTimeout(2);

            await db.Redirects.AnyAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("SQLite readiness check failed.");
        }
    }
}
