namespace MyEmlViewer.Core.Rendering;

public enum BodyViewMode
{
    Html,
    Text,
    Source,
}

/// <summary>A link shown in the body. <see cref="Text"/> is the visible anchor text when it differs from the URL.</summary>
public sealed record LinkInfo(string Url, string? Text);

/// <summary>A complete HTML page for the body WebView plus the links it contains.</summary>
public sealed record RenderedView(BodyViewMode Mode, string Html, IReadOnlyList<LinkInfo> Links, string? Notice);

/// <summary>Collects links in document order, de-duplicated by URL.</summary>
internal sealed class LinkCollector
{
    readonly List<LinkInfo> _links = [];
    readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    public IReadOnlyList<LinkInfo> Links => _links;

    public void Add(string url, string? text)
    {
        text = NormalizeText(text);
        if (text is not null && IsSameAsUrl(text, url))
            text = null;

        if (_index.TryGetValue(url, out var i))
        {
            if (_links[i].Text is null && text is not null)
                _links[i] = _links[i] with { Text = text };
            return;
        }

        _index[url] = _links.Count;
        _links.Add(new LinkInfo(url, text));
    }

    static string? NormalizeText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var collapsed = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return collapsed.Length > 200 ? collapsed[..200] + "…" : collapsed;
    }

    internal static bool IsSameAsUrl(string text, string url)
    {
        static string Strip(string s)
        {
            s = s.Trim().TrimEnd('/');
            foreach (var prefix in new[] { "mailto:", "https://", "http://", "ftp://" })
                if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return s[prefix.Length..];
            return s;
        }

        return string.Equals(Strip(text), Strip(url), StringComparison.OrdinalIgnoreCase);
    }
}
