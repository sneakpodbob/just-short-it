using JustShortIt.Model;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.WebUtilities;

namespace JustShortIt.Service;

public sealed class ShortLinkBuilder(Uri? publicBaseUrl)
{
    private readonly string? _prefix = publicBaseUrl is null ? null : WithTrailingSlash(publicBaseUrl.AbsoluteUri);

    public string Build(HttpRequest request, string id)
    {
        var prefix = _prefix ?? WithTrailingSlash(UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase));

        // Old databases can contain dot aliases, which browsers normalize when used as path segments.
        return RedirectAlias.IsDotSegment(id)
            ? QueryHelpers.AddQueryString(prefix, "id", id)
            : prefix + Uri.EscapeDataString(id);
    }

    private static string WithTrailingSlash(string url) => url.EndsWith('/') ? url : url + "/";
}
