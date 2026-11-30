using JustShortIt.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace JustShortIt.Tests;

public class ReservedIdProviderTests
{
    /// <summary>
    /// Verifies literal route segments and root-level assets are reserved case-insensitively.
    /// </summary>
    [Test]
    public async Task ReservedIds_IncludeLiteralRouteSegmentsAndFiles()
    {
        var endpoints = new Endpoint[]
        {
            CreateRouteEndpoint("Login"),
            CreateRouteEndpoint("Logout"),
            CreateRouteEndpoint("Urls/{id}"),
            CreateRouteEndpoint("Inspect/{id?}"),
            CreateRouteEndpoint("{id?}")
        };

        var directory = Directory.CreateTempSubdirectory("jsi-webroot-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory.FullName, "favicon.ico"), string.Empty);
            using var webRoot = new PhysicalFileProvider(directory.FullName);
            var environment = WebApplication.CreateSlimBuilder().Environment;
            environment.WebRootFileProvider = webRoot;
            var provider = new ReservedIdProvider([new TestEndpointDataSource(endpoints)], environment);

            await Assert.That(provider.ReservedIds.Contains("Login")).IsTrue();
            await Assert.That(provider.ReservedIds.Contains("login")).IsTrue();
            await Assert.That(provider.ReservedIds.Contains("Urls")).IsTrue();
            await Assert.That(provider.ReservedIds.Contains("Inspect")).IsTrue();
            await Assert.That(provider.ReservedIds.Contains("FAVICON.ICO")).IsTrue();
            await Assert.That(provider.ReservedIds.Contains("id")).IsFalse();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static RouteEndpoint CreateRouteEndpoint(string pattern)
    {
        return new RouteEndpoint(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse(pattern),
            order: 0,
            EndpointMetadataCollection.Empty,
            displayName: pattern);
    }

    private sealed class TestEndpointDataSource(IReadOnlyList<Endpoint> endpoints) : EndpointDataSource
    {
        public override IReadOnlyList<Endpoint> Endpoints => endpoints;

        public override IChangeToken GetChangeToken() => new CancellationChangeToken(CancellationToken.None);
    }
}
