using MyEmlViewer.Core.Rendering;

namespace MyEmlViewer.Core.Tests;

public class HtmlBodyProcessorTests
{
    static readonly Dictionary<string, InlineResource> NoInline = new();

    static HtmlBodyProcessor.Result Process(string html, Dictionary<string, InlineResource>? inline = null) =>
        HtmlBodyProcessor.Process(html, inline ?? NoInline);

    [Test]
    public void Removes_scripts_frames_meta_and_base()
    {
        var html = Process("""
            <html><head><meta http-equiv="refresh" content="0;url=https://x.example.com"><base href="https://evil.example.com/">
            <script>location='https://x.example.com'</script><title>T</title></head>
            <body><p>Hi</p><iframe src="https://x.example.com"></iframe><noscript><p>ns</p></noscript>
            <object data="x.swf"><p>fallback</p></object></body></html>
            """).Html;

        Assert.That(html, Does.Not.Contain("<script").IgnoreCase);
        Assert.That(html, Does.Not.Contain("location="));
        Assert.That(html, Does.Not.Contain("<meta").IgnoreCase);
        Assert.That(html, Does.Not.Contain("<base").IgnoreCase);
        Assert.That(html, Does.Not.Contain("<iframe").IgnoreCase);
        Assert.That(html, Does.Not.Contain("<title").IgnoreCase);
        Assert.That(html, Does.Not.Contain("<object").IgnoreCase);
        Assert.That(html, Does.Contain("<p>Hi</p>"));
        Assert.That(html, Does.Contain("fallback"), "object fallback content is kept");
        Assert.That(html, Does.Not.Contain("ns</p>"));
    }

    [Test]
    public void Removes_event_handlers_javascript_urls_and_targets()
    {
        var html = Process("""<a href="javascript:alert(1)" onclick="x()">a</a><a href=" JaVa&#x09;script:alert(1)">b</a><a href="https://ok.example.com" target="_blank" ping="https://t.example.com">c</a><img src="x.png" onerror="y()">""").Html;

        Assert.That(html, Does.Not.Contain("javascript").IgnoreCase);
        Assert.That(html, Does.Not.Contain("onclick").IgnoreCase);
        Assert.That(html, Does.Not.Contain("onerror").IgnoreCase);
        Assert.That(html, Does.Not.Contain("target=").IgnoreCase);
        Assert.That(html, Does.Not.Contain("ping=").IgnoreCase);
        Assert.That(html, Does.Contain("href=\"https://ok.example.com\""));
    }

    [Test]
    public void Marks_links_and_shows_real_target_in_title()
    {
        var result = Process("""<p><a class="btn" href="https://example.com/account">Manage</a></p>""");

        Assert.That(result.Html, Does.Contain("class=\"btn eml-link\""));
        Assert.That(result.Html, Does.Contain("title=\"https://example.com/account\""));
        Assert.That(result.Links, Is.EqualTo(new[] { new LinkInfo("https://example.com/account", "Manage") }));
    }

    [Test]
    public void Linkifies_bare_urls_in_text_but_not_inside_links_or_styles()
    {
        var result = Process("""
            <style>.a { background: url(https://img.example.com/bg.png) }</style>
            <p>Status: https://status.example.com/42 and www.example.com.</p>
            <a href="https://docs.example.com">https://docs.example.com</a>
            <textarea>https://not-linked.example.com</textarea>
            """);

        Assert.That(result.Html, Does.Contain("<a class=\"eml-link eml-auto\" href=\"https://status.example.com/42\""));
        Assert.That(result.Html, Does.Contain("href=\"http://www.example.com\""));
        Assert.That(result.Html, Does.Contain("url(https://img.example.com/bg.png)"), "CSS left untouched");
        Assert.That(result.Html, Does.Not.Contain("href=\"https://not-linked.example.com\""));
        Assert.That(result.Links.Select(l => l.Url), Is.EqualTo(new[]
        {
            "https://status.example.com/42", "http://www.example.com", "https://docs.example.com",
        }));
        Assert.That(result.Links[2].Text, Is.Null, "anchor text equal to the URL isn't repeated");
    }

    [Test]
    public void Text_is_reencoded_safely()
    {
        var html = Process("<p>1 &lt; 2 &amp;&amp; <b>bold</b> &quot;q&quot;</p>").Html;
        Assert.That(html, Does.Contain("1 &lt; 2 &amp;&amp; <b>bold</b> \"q\""));
    }

    [Test]
    public void Resolves_cid_images_and_css_urls_to_data_uris()
    {
        var inline = new Dictionary<string, InlineResource>(StringComparer.OrdinalIgnoreCase)
        {
            ["logo@example.com"] = new("image/png", [1, 2, 3]),
        };

        var html = Process("""<div style="background:url('cid:logo@example.com')"><img src="cid:logo@example.com"><img src="cid:missing@x"></div>""", inline).Html;

        Assert.That(html, Does.Contain("src=\"data:image/png;base64,AQID\""));
        Assert.That(html, Does.Contain("url(&quot;data:image/png;base64,AQID&quot;)"));
        Assert.That(html, Does.Not.Contain("cid:missing"));
    }

    [Test]
    public void Keeps_doctype_separately()
    {
        var result = Process("<!DOCTYPE html><html><body>x</body></html>");
        Assert.That(result.DocType, Is.EqualTo("<!DOCTYPE html>").IgnoreCase);
        Assert.That(result.Html, Does.Not.Contain("DOCTYPE").IgnoreCase);
    }

    [Test]
    public void Unclosed_anchor_does_not_swallow_linkification_of_later_text()
    {
        var result = Process("""<a href="#top">top<a href="https://a.example.com">a</a> then https://later.example.com""");
        Assert.That(result.Links.Select(l => l.Url), Does.Contain("https://later.example.com"));
    }

    [Test]
    public void Scheme_relative_and_unc_references_become_https()
    {
        var html = Process("""
            <style>@import "//fonts.example.com/a.css"; .x { background: url(\\attacker\share\a.png) }</style>
            <img src="\\attacker\share\b.png"><img src="//cdn.example.com/c.png"><div style="background-image:url('//cdn.example.com/d.png')"></div>
            """).Html;

        Assert.That(html, Does.Contain("@import \"https://fonts.example.com/a.css\""));
        Assert.That(html, Does.Contain("url(https://attacker\\share\\a.png)"));
        Assert.That(html, Does.Contain("src=\"https://attacker/share/b.png\""));
        Assert.That(html, Does.Contain("src=\"https://cdn.example.com/c.png\""));
        Assert.That(html, Does.Contain("url('https://cdn.example.com/d.png')"));
        Assert.That(html, Does.Not.Contain("\\\\attacker"));
    }

    [TestCase("https://example.com", true)]
    [TestCase("mailto:a@b.c", true)]
    [TestCase("images/a.png", true)]
    [TestCase("data:image/png;base64,AA==", true)]
    [TestCase("data:text/html,<script>", false)]
    [TestCase("data:image/svg+xml,<svg onload=x>", false)]
    [TestCase("vbscript:msgbox", false)]
    [TestCase("emlviewer://copy?u=x", false)]
    public void IsSafeUrl(string url, bool expected)
    {
        Assert.That(HtmlBodyProcessor.IsSafeUrl(url), Is.EqualTo(expected));
    }
}
