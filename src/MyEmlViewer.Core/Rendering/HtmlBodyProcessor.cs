using System.Text;
using System.Text.RegularExpressions;
using MimeKit.Text;

namespace MyEmlViewer.Core.Rendering;

/// <summary>
/// Makes an email's HTML body safe to show in a WebView and prepares its links:
/// <list type="bullet">
/// <item>removes scripts, frames, plug-ins, forms, meta/base tags, event handlers and javascript: URLs
/// (a navigation in the viewer launches the browser, so nothing may navigate on its own);</item>
/// <item>tags every real link with <c>eml-link</c> (highlighted by the page CSS) and a tooltip showing its true target;</item>
/// <item>turns bare URLs in the text into links;</item>
/// <item>replaces <c>cid:</c> references with data: URIs so inline images render.</item>
/// </list>
/// The page-level Content-Security-Policy is a second layer on top of this.
/// </summary>
internal static partial class HtmlBodyProcessor
{
    internal sealed record Result(string Html, string? DocType, IReadOnlyList<LinkInfo> Links);

    // Removed together with everything inside them.
    static readonly HashSet<string> DropWithContent = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "iframe", "frameset", "noscript", "noembed", "noframes", "template", "title",
    };

    // The tag is removed; any content is kept (object/applet fallback content is meant for exactly this case).
    static readonly HashSet<string> DropTagOnly = new(StringComparer.OrdinalIgnoreCase)
    {
        "meta", "base", "frame", "embed", "object", "applet", "param", "form", "portal",
    };

    static readonly HashSet<string> UrlAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "href", "src", "action", "formaction", "background", "poster", "lowsrc", "dynsrc", "cite", "longdesc", "xlink:href",
    };

    static readonly HashSet<string> RemovedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "target", "srcdoc", "ping", "formtarget", "http-equiv",
    };

    // Text inside these is never auto-linked.
    static readonly HashSet<string> NoLinkifyContainers = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "textarea", "select", "option", "button", "style",
    };

    [GeneratedRegex("""url\(\s*(['"]?)cid:([^'")\s]+)\1\s*\)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CssCidUrlRegex();

    // url(//host/x) / url(\\host\x) and @import "//host/x.css": scheme-relative references.
    [GeneratedRegex("""(url\(\s*['"]?\s*|@import\s+['"])[/\\]{2}""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CssSchemeRelativeRegex();

    public static Result Process(string html, IReadOnlyDictionary<string, InlineResource> inline)
    {
        var output = new StringBuilder(html.Length + 1024);
        var links = new LinkCollector();
        string? docType = null;

        string? skipping = null;   // name of the element whose content is being dropped
        var skipDepth = 0;
        var openContainers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var inStyle = false;

        string? anchorHref = null; // set while inside <a href> so the visible text can be collected
        StringBuilder? anchorText = null;

        void CloseAnchor()
        {
            if (anchorHref is not null)
                links.Add(anchorHref, anchorText?.ToString());
            anchorHref = null;
            anchorText = null;
        }

        var tokenizer = new HtmlTokenizer(new StringReader(html));
        while (tokenizer.ReadNextToken(out var token))
        {
            if (skipping is not null)
            {
                if (token is HtmlTagToken t && t.Name.Equals(skipping, StringComparison.OrdinalIgnoreCase) && !t.IsEmptyElement)
                {
                    skipDepth += t.IsEndTag ? -1 : 1;
                    if (skipDepth == 0)
                        skipping = null;
                }
                continue;
            }

            switch (token)
            {
                case HtmlDocTypeToken doctype:
                    docType ??= doctype.ToString();
                    break;

                case HtmlCommentToken:
                case HtmlCDataToken:
                case HtmlScriptDataToken:
                    break;

                case HtmlDataToken data:
                    if (inStyle)
                    {
                        output.Append(SanitizeCss(data.Data, inline));
                    }
                    else if (anchorHref is not null)
                    {
                        anchorText!.Append(data.Data);
                        AppendEncoded(output, data.Data);
                    }
                    else if (openContainers.Count > 0)
                    {
                        AppendEncoded(output, data.Data);
                    }
                    else
                    {
                        AppendLinkified(output, data.Data, links);
                    }
                    break;

                case HtmlTagToken tag:
                    var name = tag.Name;

                    if (DropWithContent.Contains(name))
                    {
                        if (!tag.IsEndTag && !tag.IsEmptyElement && !tag.Id.IsEmptyElement())
                        {
                            skipping = name;
                            skipDepth = 1;
                        }
                        break;
                    }

                    if (DropTagOnly.Contains(name))
                        break;

                    if (name.Equals("link", StringComparison.OrdinalIgnoreCase) && !IsStylesheetLink(tag))
                        break;

                    // <xmp>/<plaintext> show raw markup; render them as <pre> instead.
                    if (name.Equals("xmp", StringComparison.OrdinalIgnoreCase) || name.Equals("plaintext", StringComparison.OrdinalIgnoreCase))
                        name = "pre";

                    if (tag.IsEndTag)
                    {
                        if (name.Equals("a", StringComparison.OrdinalIgnoreCase))
                            CloseAnchor();
                        if (name.Equals("style", StringComparison.OrdinalIgnoreCase))
                            inStyle = false;
                        if (NoLinkifyContainers.Contains(name) && openContainers.TryGetValue(name, out var n))
                        {
                            if (n <= 1) openContainers.Remove(name);
                            else openContainers[name] = n - 1;
                        }

                        output.Append("</").Append(name).Append('>');
                        break;
                    }

                    var isAnchor = name.Equals("a", StringComparison.OrdinalIgnoreCase);
                    var isArea = name.Equals("area", StringComparison.OrdinalIgnoreCase);
                    if (isAnchor)
                    {
                        // Anchors don't nest: browsers implicitly close an open <a> when a new one starts.
                        CloseAnchor();
                        openContainers.Remove("a");
                    }

                    var attributes = SanitizeAttributes(tag, inline, out var href);

                    if ((isAnchor || isArea) && href is not null && UrlFinder.ToNavigableUrl(href) is { } linkUrl)
                    {
                        SetAttribute(attributes, "href", linkUrl);
                        SetAttribute(attributes, "title", linkUrl);
                        if (isAnchor)
                        {
                            AddClass(attributes, "eml-link");
                            if (!tag.IsEmptyElement)
                            {
                                anchorHref = linkUrl;
                                anchorText = new StringBuilder();
                            }
                        }
                        else
                        {
                            links.Add(linkUrl, GetAttribute(attributes, "alt"));
                        }
                    }
                    else if (anchorHref is not null && name.Equals("img", StringComparison.OrdinalIgnoreCase)
                             && GetAttribute(attributes, "alt") is { Length: > 0 } alt)
                    {
                        anchorText!.Append(' ').Append(alt).Append(' ');
                    }

                    WriteStartTag(output, name, attributes, tag.IsEmptyElement);

                    if (tag.IsEmptyElement || tag.Id.IsEmptyElement())
                        break;

                    if (name.Equals("style", StringComparison.OrdinalIgnoreCase))
                        inStyle = true;
                    if (NoLinkifyContainers.Contains(name))
                        openContainers[name] = openContainers.GetValueOrDefault(name) + 1;
                    break;
            }
        }

        CloseAnchor();
        return new Result(output.ToString(), docType, links.Links);
    }

    static List<KeyValuePair<string, string?>> SanitizeAttributes(
        HtmlTagToken tag,
        IReadOnlyDictionary<string, InlineResource> inline,
        out string? href)
    {
        href = null;
        var result = new List<KeyValuePair<string, string?>>(tag.Attributes.Count);

        foreach (var attribute in tag.Attributes)
        {
            var name = attribute.Name;
            var value = attribute.Value;

            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || RemovedAttributes.Contains(name))
                continue;

            if (UrlAttributes.Contains(name) && value is not null)
            {
                value = MakeSchemeRelativeExplicit(value);
                var trimmed = value.Trim();
                if (trimmed.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
                {
                    if (name.Equals("href", StringComparison.OrdinalIgnoreCase))
                        continue; // a link to an attachment; nothing to navigate to
                    var dataUri = ResolveCid(trimmed[4..], inline);
                    if (dataUri is null)
                        continue;
                    value = dataUri;
                }
                else if (!IsSafeUrl(trimmed))
                {
                    continue;
                }

                if (name.Equals("href", StringComparison.OrdinalIgnoreCase))
                    href = value.Trim();
            }
            else if (name.Equals("style", StringComparison.OrdinalIgnoreCase) && value is not null)
            {
                value = SanitizeCss(value, inline);
            }

            result.Add(new KeyValuePair<string, string?>(name, value));
        }

        return result;
    }

    internal static bool IsSafeUrl(string url)
    {
        // Strip whitespace/control characters browsers ignore inside schemes ("java\tscript:").
        var compact = new string(url.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c)).ToArray());
        var colon = compact.IndexOf(':');
        if (colon <= 0)
            return true; // relative URL or fragment

        var slash = compact.IndexOfAny(['/', '?', '#']);
        if (slash >= 0 && slash < colon)
            return true; // the ':' is part of a path/query, not a scheme

        var scheme = compact[..colon].ToLowerInvariant();
        return scheme switch
        {
            "http" or "https" or "ftp" or "mailto" or "tel" => true,
            "data" => compact.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) &&
                      !compact.StartsWith("data:image/svg", StringComparison.OrdinalIgnoreCase),
            _ => false, // javascript:, vbscript:, file:, our own emlviewer: scheme, …
        };
    }

    static bool IsStylesheetLink(HtmlTagToken tag) =>
        tag.Attributes.Any(a => a.Name.Equals("rel", StringComparison.OrdinalIgnoreCase) &&
                                (a.Value ?? "").Contains("stylesheet", StringComparison.OrdinalIgnoreCase));

    static string? ResolveCid(string contentId, IReadOnlyDictionary<string, InlineResource> inline)
    {
        var id = contentId.Trim().Trim('<', '>');
        if (!inline.TryGetValue(id, out var resource))
        {
            var unescaped = Uri.UnescapeDataString(id);
            if (!inline.TryGetValue(unescaped, out resource))
                return null;
        }

        return $"data:{resource.MimeType};base64,{Convert.ToBase64String(resource.Content)}";
    }

    static string SanitizeCss(string css, IReadOnlyDictionary<string, InlineResource> inline)
    {
        if (css.Contains("cid:", StringComparison.OrdinalIgnoreCase))
        {
            css = CssCidUrlRegex().Replace(css, m =>
                ResolveCid(m.Groups[2].Value, inline) is { } dataUri ? $"url(\"{dataUri}\")" : "none");
        }

        return CssSchemeRelativeRegex().Replace(css, "${1}https://");
    }

    /// <summary>
    /// "//host/x" and "\\host\x" would resolve against the page's own scheme – for a file:// page that is a
    /// Windows file-share (UNC) request. Make them explicit https:// URLs, which is what a mail client would fetch.
    /// </summary>
    internal static string MakeSchemeRelativeExplicit(string url)
    {
        var trimmed = url.TrimStart();
        if (trimmed.Length >= 2 && trimmed[0] is ('/' or '\\') && trimmed[1] is ('/' or '\\'))
            return "https://" + trimmed[2..].Replace('\\', '/');
        return url;
    }

    static void AppendLinkified(StringBuilder output, string text, LinkCollector links)
    {
        var position = 0;
        foreach (var match in UrlFinder.Find(text))
        {
            AppendEncoded(output, text.AsSpan(position, match.Index - position));
            output.Append("<a class=\"eml-link eml-auto\" href=\"");
            AppendAttributeEncoded(output, match.Url);
            output.Append("\" title=\"");
            AppendAttributeEncoded(output, match.Url);
            output.Append("\">");
            AppendEncoded(output, match.Text);
            output.Append("</a>");
            links.Add(match.Url, null);
            position = match.Index + match.Length;
        }

        AppendEncoded(output, text.AsSpan(position));
    }

    static void WriteStartTag(StringBuilder output, string name, List<KeyValuePair<string, string?>> attributes, bool selfClosing)
    {
        output.Append('<').Append(name);
        foreach (var (key, value) in attributes)
        {
            output.Append(' ').Append(key);
            if (value is not null)
            {
                output.Append("=\"");
                AppendAttributeEncoded(output, value);
                output.Append('"');
            }
        }
        output.Append(selfClosing ? " />" : ">");
    }

    static string? GetAttribute(List<KeyValuePair<string, string?>> attributes, string name) =>
        attributes.FirstOrDefault(a => a.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    static void SetAttribute(List<KeyValuePair<string, string?>> attributes, string name, string value)
    {
        var i = attributes.FindIndex(a => a.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) attributes[i] = new(attributes[i].Key, value);
        else attributes.Add(new(name, value));
    }

    static void AddClass(List<KeyValuePair<string, string?>> attributes, string cssClass)
    {
        var existing = GetAttribute(attributes, "class");
        SetAttribute(attributes, "class", string.IsNullOrWhiteSpace(existing) ? cssClass : existing + " " + cssClass);
    }

    internal static void AppendEncoded(StringBuilder output, ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            switch (c)
            {
                case '&': output.Append("&amp;"); break;
                case '<': output.Append("&lt;"); break;
                case '>': output.Append("&gt;"); break;
                default: output.Append(c); break;
            }
        }
    }

    internal static void AppendAttributeEncoded(StringBuilder output, ReadOnlySpan<char> text)
    {
        foreach (var c in text)
        {
            switch (c)
            {
                case '&': output.Append("&amp;"); break;
                case '<': output.Append("&lt;"); break;
                case '>': output.Append("&gt;"); break;
                case '"': output.Append("&quot;"); break;
                default: output.Append(c); break;
            }
        }
    }
}
