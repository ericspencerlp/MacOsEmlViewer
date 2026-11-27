using MyEmlViewer.Core.Rendering;
using static MyEmlViewer.Core.Tests.EmlDocumentTests;

namespace MyEmlViewer.Core.Tests;

public class ViewRendererTests
{
    [Test]
    public async Task Html_view_is_sanitized_has_csp_and_resolves_inline_images()
    {
        var doc = await EmlDocument.LoadAsync(Sample("digest-html-and-text.eml"));
        var view = ViewRenderer.Render(doc, BodyViewMode.Html);

        Assert.That(view.Mode, Is.EqualTo(BodyViewMode.Html));
        Assert.That(view.Html, Does.StartWith("<!DOCTYPE html>").IgnoreCase);
        Assert.That(view.Html, Does.Contain("Content-Security-Policy"));
        Assert.That(view.Html, Does.Contain("script-src 'nonce-"));
        Assert.That(view.Html, Does.Not.Contain("script-ran"), "the message's own script is gone");
        Assert.That(view.Html, Does.Not.Contain("should-not-auto-open"), "meta refresh is gone");
        Assert.That(view.Html, Does.Not.Contain("cid:"), "inline image references are resolved");
        Assert.That(view.Html, Does.Contain("data:image/png;base64,"));
        Assert.That(view.Html.Split("<script").Length - 1, Is.EqualTo(1), "only our own script remains");

        var urls = view.Links.Select(l => l.Url).ToList();
        Assert.That(urls, Does.Contain("https://example.com/releases/2026-10?utm_source=digest&utm_medium=email"));
        Assert.That(urls, Does.Contain("http://www.example.com/docs"));
        Assert.That(urls, Does.Contain("https://status.example.com/incidents/42"));
        Assert.That(urls, Does.Contain("mailto:support@example.com"));
        Assert.That(urls, Does.Not.Contain("javascript:alert('nope')"));
        Assert.That(view.Links.Single(l => l.Url == "https://example.com/promo").Text, Is.EqualTo("Acme logo"));
    }

    [Test]
    public async Task Text_view_uses_text_part_and_highlights_links()
    {
        var doc = await EmlDocument.LoadAsync(Sample("plain-text-only.eml"));
        var view = ViewRenderer.Render(doc, BodyViewMode.Text);

        Assert.That(view.Notice, Is.Null);
        Assert.That(view.Html, Does.Contain("<a class=\"eml-link\" href=\"https://github.com/example/project\""));
        Assert.That(view.Html, Does.Contain("&lt;<a class=\"eml-link\" href=\"https://example.net/angle\""));
        Assert.That(view.Links.Select(l => l.Url), Does.Contain("ftp://ftp.example.net/pub/file.tar.gz"));
        Assert.That(view.Links.Select(l => l.Url), Does.Contain("https://en.wikipedia.org/wiki/Fish_(disambiguation)"));
        Assert.That(view.Links.Any(l => l.Url.Contains("query=one&other=two#fragment")), Is.True, "long QP-wrapped URL is intact");
        Assert.That(view.Links.Select(l => l.Url), Has.None.Contains("user@"));
    }

    [Test]
    public async Task Html_only_message_text_view_is_converted_with_notice()
    {
        var doc = await EmlDocument.LoadAsync(Sample("html-only-receipt.eml"));

        Assert.That(doc.HasText, Is.False);
        var view = ViewRenderer.Render(doc, BodyViewMode.Text);

        Assert.That(view.Mode, Is.EqualTo(BodyViewMode.Text));
        Assert.That(view.Notice, Does.Contain("converted from the HTML"));
        Assert.That(view.Html, Does.Contain("here &lt;<a class=\"eml-link\" href=\"https://track.shop.example/p/ABC123\""));
        Assert.That(view.Links.Select(l => l.Url), Does.Contain("http://www.shop.example/help"));
    }

    [Test]
    public async Task Source_view_shows_headers_encoded()
    {
        var doc = await EmlDocument.LoadAsync(Sample("forward-with-attachments.eml"));
        var view = ViewRenderer.Render(doc, BodyViewMode.Source);

        Assert.That(view.Mode, Is.EqualTo(BodyViewMode.Source));
        Assert.That(view.Html, Does.Contain("Subject: Fwd: Original question"));
        Assert.That(view.Html, Does.Contain("From: Jane Doe &lt;jane@example.net&gt;"));
        Assert.That(view.Html, Does.Contain("eml-source"));
        Assert.That(view.Links, Is.Empty, "raw source isn't linkified (quoted-printable would break URLs)");
        Assert.That(view.Html, Does.Not.Contain("<a "));
    }

    [Test]
    public void LinkifyText_encodes_markup()
    {
        var (html, links) = ViewRenderer.LinkifyText("<b>x</b> & https://a.example.com/?q=<1>");
        Assert.That(html, Does.StartWith("&lt;b&gt;x&lt;/b&gt; &amp; <a class=\"eml-link\" href=\"https://a.example.com/?q=\""));
        Assert.That(links, Has.Count.EqualTo(1));
    }
}
