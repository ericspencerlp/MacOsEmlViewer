using System.Text.RegularExpressions;

namespace MyEmlViewer.Core.Rendering;

/// <summary>A URL found in plain text. <see cref="Index"/>/<see cref="Length"/> refer to the original text.</summary>
public readonly record struct UrlMatch(int Index, int Length, string Text, string Url);

/// <summary>Finds http(s)/ftp URLs and bare "www." hosts in plain text.</summary>
public static partial class UrlFinder
{
    // Candidate: scheme:// or www. followed by anything that isn't whitespace or a character that
    // can't appear unescaped in a URL (.NET's \s also covers NBSP and the Unicode line separators).
    // Trailing punctuation is trimmed afterwards.
    // The look-behind keeps us out of the middle of words, paths and e-mail addresses (user@www.x.com).
    [GeneratedRegex("""(?<![\w@./\-])(?:(?:https?|ftp)://|www\.)[^\s<>"'`]+""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CandidateRegex();

    static readonly string[] LinkSchemes = ["http", "https", "ftp", "mailto"];

    public static IEnumerable<UrlMatch> Find(string text)
    {
        if (string.IsNullOrEmpty(text))
            yield break;

        foreach (Match m in CandidateRegex().Matches(text))
        {
            var raw = TrimTrailing(m.Value);
            if (ToNavigableUrl(raw) is { } url)
                yield return new UrlMatch(m.Index, raw.Length, raw, url);
        }
    }

    /// <summary>
    /// Turns what the user sees ("www.example.com", "https://x.y/z") into an absolute URL we are willing
    /// to launch, or null if it isn't one.
    /// </summary>
    public static string? ToNavigableUrl(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return null;

        var value = candidate.Trim();
        if (value.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            value = "http://" + value;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !IsLinkScheme(uri.Scheme))
            return null;

        if (uri.Scheme != Uri.UriSchemeMailto && (string.IsNullOrEmpty(uri.Host) || !uri.Host.Contains('.') && uri.Host != "localhost"))
            return null;

        // Keep the text as written (Uri.AbsoluteUri would re-encode / normalise it).
        return value;
    }

    public static bool IsLinkScheme(string scheme) =>
        LinkSchemes.Contains(scheme, StringComparer.OrdinalIgnoreCase);

    static string TrimTrailing(string s)
    {
        while (s.Length > 0)
        {
            var c = s[^1];
            if (".,;:!?*'\"".Contains(c) ||
                (c == ')' && Count(s, '(') < Count(s, ')')) ||
                (c == ']' && Count(s, '[') < Count(s, ']')) ||
                (c == '}' && Count(s, '{') < Count(s, '}')))
            {
                s = s[..^1];
                continue;
            }
            break;
        }
        return s;
    }

    static int Count(string s, char c)
    {
        var n = 0;
        foreach (var ch in s)
            if (ch == c) n++;
        return n;
    }
}
