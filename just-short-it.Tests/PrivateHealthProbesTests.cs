using System.Net;
using JustShortIt.Service;
using JustShortIt.Service.HealthChecks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JustShortIt.Tests;

public class PrivateHealthProbesTests
{
    [Test]
    public async Task ProbePaths_RequireLoopbackOnThePrivatePort()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddHealthChecks();
        await using var app = builder.Build();
        app.MapPrivateHealthProbes();
        app.MapGet("/example", () => "redirect handler");
        var pipeline = BuildPipeline(app);

        var publicProbe = await RequestAsync(app, pipeline, "/health/ready", 8081, IPAddress.Loopback, IPAddress.Loopback);
        await Assert.That(publicProbe).IsEqualTo((StatusCodes.Status404NotFound, string.Empty));

        var externalIp = IPAddress.Parse("192.0.2.10");
        var externalProbe = await RequestAsync(app, pipeline, "/health/live", 8082, externalIp, externalIp);
        await Assert.That(externalProbe).IsEqualTo((StatusCodes.Status404NotFound, string.Empty));

        var publicApp = await RequestAsync(app, pipeline, "/example", 8081, externalIp, externalIp);
        await Assert.That(publicApp).IsEqualTo((StatusCodes.Status200OK, "redirect handler"));

        var privateApp = await RequestAsync(app, pipeline, "/example", 8082, IPAddress.Loopback, IPAddress.Loopback);
        await Assert.That(privateApp).IsEqualTo((StatusCodes.Status404NotFound, string.Empty));
    }

    [Test]
    public async Task PrivateProbes_ReturnOnlyStatusAndCheckAnEmptySqliteTable()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddDbContext<JustShortItDbContext>(options => options.UseSqlite(connection));
        builder.Services.AddHealthChecks().AddCheck<SqliteHealthCheck>("sqlite");
        await using var app = builder.Build();
        app.MapPrivateHealthProbes();
        var pipeline = BuildPipeline(app);

        var live = await RequestAsync(app, pipeline, "/health/live", 8082, IPAddress.Loopback, IPAddress.Loopback);
        await Assert.That(live).IsEqualTo((StatusCodes.Status200OK, string.Empty));

        var unavailable = await RequestAsync(app, pipeline, "/health/ready", 8082, IPAddress.Loopback, IPAddress.Loopback);
        await Assert.That(unavailable).IsEqualTo((StatusCodes.Status503ServiceUnavailable, string.Empty));

        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<JustShortItDbContext>().Database.EnsureCreatedAsync();

        var ready = await RequestAsync(app, pipeline, "/health/ready", 8082, IPAddress.Loopback, IPAddress.Loopback);
        await Assert.That(ready).IsEqualTo((StatusCodes.Status200OK, string.Empty));
    }

    private static RequestDelegate BuildPipeline(WebApplication app)
    {
        var pipeline = (IApplicationBuilder)app;
        pipeline.UseRouting();
        pipeline.UseEndpoints(_ => { });
        return pipeline.Build();
    }

    private static async Task<(int Status, string Body)> RequestAsync(
        WebApplication app, RequestDelegate pipeline, string path, int port, IPAddress local, IPAddress remote)
    {
        await using var scope = app.Services.CreateAsyncScope();
        using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path;
        context.Request.Host = new HostString("localhost", 8082);
        context.Request.Headers["X-Forwarded-For"] = IPAddress.Loopback.ToString();
        context.Connection.LocalPort = port;
        context.Connection.LocalIpAddress = local;
        context.Connection.RemoteIpAddress = remote;
        context.Response.Body = body;

        await pipeline(context);
        body.Position = 0;
        using var reader = new StreamReader(body);
        return (context.Response.StatusCode, await reader.ReadToEndAsync());
    }
}
