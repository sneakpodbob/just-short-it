using JustShortIt.Model;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.WebUtilities;

namespace JustShortIt.Service;

public sealed class ShortLinkBuilder(Uri? publicBaseUrl)
{
    private readonly string? _root = publicBaseUrl is null ? null : publicBaseUrl.GetLeftPart(UriPartial.Authority) + "/";

    public string Build(HttpRequest request, string id)
    {
        var root = _root ?? UriHelper.BuildAbsolute(request.Scheme, request.Host, path: "/");

        // Old databases can contain dot aliases, which browsers normalize when used as path segments.
        return RedirectAlias.IsDotSegment(id)
            ? QueryHelpers.AddQueryString(root, "id", id)
            : root + Uri.EscapeDataString(id);
    }
}
