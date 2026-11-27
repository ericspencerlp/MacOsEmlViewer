using System.Text;

namespace MyEmlViewer.Core.Rendering;

/// <summary>Produces the WebView page for a message in a given view mode.</summary>
public static class ViewRenderer
{
    /// <summary>The Source view is capped so a message with large attachments doesn't bog down the WebView.</summary>
    public const int MaxSourceChars = 2_000_000;

    public static RenderedView Render(EmlDocument document, BodyViewMode mode)
    {
        if (mode == BodyViewMode.Html && document.HasHtml)
        {
            var result = HtmlBodyProcessor.Process(document.HtmlBody!, document.InlineResources);
            return new RenderedView(BodyViewMode.Html, PageTemplate.EmailPage(result.Html, result.DocType), result.Links, null);
        }

        if (mode == BodyViewMode.Source)
        {
            // The raw source isn't linkified: quoted-printable soft line breaks and "=3D" escapes would
            // produce broken, misleading links. Use the HTML or Text view to work with links.
            var raw = document.GetRawSource(MaxSourceChars, out var truncated);
            var encoded = new StringBuilder(raw.Length + raw.Length / 16);
            HtmlBodyProcessor.AppendEncoded(encoded, raw);
            var notice = truncated
                ? $"Showing the first {MaxSourceChars / 1_000_000} million characters of a {EmlAttachment.FormatSize(document.FileSize)} file."
                : null;
            return new RenderedView(BodyViewMode.Source, PageTemplate.TextPage(encoded.ToString(), monospace: true), [], notice);
        }

        // Text view (also used for "Html" when the message has no HTML part).
        string text;
        string? textNotice = null;
        if (document.HasText)
        {
            text = document.TextBody!;
        }
        else if (document.HasHtml)
        {
            text = HtmlToPlainText.Convert(document.HtmlBody!);
            textNotice = "This message has no plain-text part – showing text converted from the HTML.";
        }
        else
        {
            text = "";
            textNotice = "This message has no text body.";
        }

        var (textHtml, textLinks) = LinkifyText(text);
        return new RenderedView(BodyViewMode.Text, PageTemplate.TextPage(textHtml, monospace: false), textLinks, textNotice);
    }

    /// <summary>HTML-encodes plain text and wraps every URL in a highlighted link.</summary>
    internal static (string Html, IReadOnlyList<LinkInfo> Links) LinkifyText(string text)
    {
        var sb = new StringBuilder(text.Length + text.Length / 8);
        var links = new LinkCollector();
        var position = 0;

        foreach (var match in UrlFinder.Find(text))
        {
            HtmlBodyProcessor.AppendEncoded(sb, text.AsSpan(position, match.Index - position));
            sb.Append("<a class=\"eml-link\" href=\"");
            HtmlBodyProcessor.AppendAttributeEncoded(sb, match.Url);
            sb.Append("\" title=\"");
            HtmlBodyProcessor.AppendAttributeEncoded(sb, match.Url);
            sb.Append("\">");
            HtmlBodyProcessor.AppendEncoded(sb, match.Text);
            sb.Append("</a>");
            links.Add(match.Url, null);
            position = match.Index + match.Length;
        }

        HtmlBodyProcessor.AppendEncoded(sb, text.AsSpan(position));
        return (sb.ToString(), links.Links);
    }
}
