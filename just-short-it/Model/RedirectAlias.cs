using System.Text.RegularExpressions;

namespace JustShortIt.Model;

public static partial class RedirectAlias
{
    public const string Pattern = "[A-Za-z0-9._-]{1,16}";

    public static bool HasValidFormat(string id) => AliasRegex().IsMatch(id);

    public static bool IsDotSegment(string id) => id is "." or "..";

    [GeneratedRegex(@"\A" + Pattern + @"\z")]
    private static partial Regex AliasRegex();
}
