using System.Diagnostics.CodeAnalysis;

namespace JustShortIt.Model;

public static class HttpUrl
{
    public static bool TryParse(string? value, [NotNullWhen(true)] out Uri? uri) =>
        Uri.TryCreate(value, UriKind.Absolute, out uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        uri.Host.Length > 0 && uri.IsWellFormedOriginalString();
}
