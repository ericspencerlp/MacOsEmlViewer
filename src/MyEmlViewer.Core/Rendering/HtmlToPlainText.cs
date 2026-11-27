using System.Text;
using System.Text.RegularExpressions;
using MimeKit.Text;

namespace MyEmlViewer.Core.Rendering;

/// <summary>
/// Converts an HTML body to readable plain text for the "Text" view of HTML-only messages.
/// Unlike a plain tag-stripper it keeps link targets: "Click here" becomes "Click here &lt;https://…&gt;",
/// so the URLs are still visible (and linkified) in text mode.
/// </summary>
internal static partial class HtmlToPlainText
{
    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "head", "style", "script", "title", "noscript", "template", "iframe", "object", "svg",
    };

    static readonly HashSet<string> Block = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "section", "article", "header", "footer", "main", "aside", "nav", "table", "tr", "ul", "ol",
        "dl", "dt", "dd", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "address", "center", "form", "fieldset",
    };

    [GeneratedRegex(@"[ \t]+\n")]
    private static partial Regex TrailingSpaceRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLinesRegex();

    public static string Convert(string html)
    {
        var sb = new StringBuilder(html.Length / 2);
        string? skipping = null;
        var skipDepth = 0;
        var preDepth = 0;
        string? anchorHref = null;
        var anchorStart = 0;

        void NewLine()
        {
            TrimEndSpaces(sb);
            if (sb.Length > 0 && sb[^1] != '\n')
                sb.Append('\n');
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
                case HtmlScriptDataToken:
                case HtmlCDataToken:
                    break;

                case HtmlDataToken data:
                    if (preDepth > 0)
                    {
                        sb.Append(data.Data);
                    }
                    else
                    {
                        foreach (var c in data.Data)
                        {
                            if (char.IsWhiteSpace(c))
                            {
                                if (sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '\n')
                                    sb.Append(' ');
                            }
                            else
                            {
                                sb.Append(c);
                            }
                        }
                    }
                    break;

                case HtmlTagToken tag:
                    var name = tag.Name;

                    if (!tag.IsEndTag && Skip.Contains(name) && !tag.IsEmptyElement)
                    {
                        skipping = name;
                        skipDepth = 1;
                        break;
                    }

                    switch (name.ToLowerInvariant())
                    {
                        case "br":
                            TrimEndSpaces(sb);
                            sb.Append('\n');
                            break;
                        case "hr":
                            NewLine();
                            sb.Append("──────────\n");
                            break;
                        case "li":
                            if (!tag.IsEndTag) { NewLine(); sb.Append("• "); }
                            break;
                        case "td" or "th":
                            if (tag.IsEndTag) sb.Append("  ");
                            break;
                        case "pre":
                            NewLine();
                            preDepth = Math.Max(0, preDepth + (tag.IsEndTag ? -1 : 1));
                            break;
                        case "img":
                            if (anchorHref is not null && GetAttribute(tag, "alt") is { Length: > 0 } alt)
                                sb.Append(alt);
                            break;
                        case "a":
                            if (!tag.IsEndTag)
                            {
                                FinishAnchor(sb, ref anchorHref, anchorStart);
                                var href = GetAttribute(tag, "href");
                                anchorHref = href is null ? null : UrlFinder.ToNavigableUrl(href.Trim());
                                anchorStart = sb.Length;
                            }
                            else
                            {
                                FinishAnchor(sb, ref anchorHref, anchorStart);
                            }
                            break;
                        default:
                            if (Block.Contains(name))
                            {
                                NewLine();
                                if (tag.IsEndTag && AddsBlankLine(name))
                                    sb.Append('\n');
                            }
                            break;
                    }
                    break;
            }
        }

        FinishAnchor(sb, ref anchorHref, anchorStart);

        var text = sb.ToString().Replace("\r\n", "\n");
        text = TrailingSpaceRegex().Replace(text, "\n");
        text = BlankLinesRegex().Replace(text, "\n\n");
        return text.Trim();
    }

    static void FinishAnchor(StringBuilder sb, ref string? href, int start)
    {
        if (href is null)
            return;

        var text = sb.ToString(start, sb.Length - start).Trim();
        if (text.Length == 0)
        {
            sb.Append('<').Append(href).Append('>');
        }
        else if (!LinkCollector.IsSameAsUrl(text, href))
        {
            TrimEndSpaces(sb);
            sb.Append(" <").Append(href).Append('>');
        }

        href = null;
    }

    static bool AddsBlankLine(string name) =>
        name.ToLowerInvariant() is "p" or "table" or "blockquote" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6";

    static string? GetAttribute(HtmlTagToken tag, string name) =>
        tag.Attributes.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    static void TrimEndSpaces(StringBuilder sb)
    {
        while (sb.Length > 0 && sb[^1] == ' ')
            sb.Length--;
    }
}
