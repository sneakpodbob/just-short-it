using System.Net;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace JustShortIt.Service.HealthChecks;

public static class PrivateHealthProbes
{
    private const int ProbePort = 8082;

    public static void MapPrivateHealthProbes(this WebApplication app)
    {
        // Read the socket endpoints before forwarded headers can replace the client address.
        app.Use(async (context, next) =>
        {
            var isHealthPath = context.Request.Path.StartsWithSegments("/health");
            var isProbePort = context.Connection.LocalPort == ProbePort;

            if (isHealthPath != isProbePort || (isProbePort && !IsLoopbackConnection(context.Connection)))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context);
        });

        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = (_, _) => Task.CompletedTask
        });

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            ResponseWriter = (_, _) => Task.CompletedTask
        });
    }

    private static bool IsLoopbackConnection(ConnectionInfo connection) =>
        connection.LocalIpAddress is { } local && IPAddress.IsLoopback(local) &&
        connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote);
}
