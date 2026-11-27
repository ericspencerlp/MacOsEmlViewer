using MyEmlViewer.Core.Rendering;

namespace MyEmlViewer.Core.Tests;

public class UrlFinderTests
{
    static string[] Urls(string text) => UrlFinder.Find(text).Select(m => m.Url).ToArray();

    [Test]
    public void Finds_http_https_and_ftp_urls()
    {
        Assert.That(Urls("a http://a.example.com b https://b.example.com/x?y=1 c ftp://f.example.com/p"),
            Is.EqualTo(new[] { "http://a.example.com", "https://b.example.com/x?y=1", "ftp://f.example.com/p" }));
    }

    [Test]
    public void Bare_www_host_gets_http_scheme_but_keeps_display_text()
    {
        var match = UrlFinder.Find("see www.example.com/docs.").Single();
        Assert.That(match.Url, Is.EqualTo("http://www.example.com/docs"));
        Assert.That(match.Text, Is.EqualTo("www.example.com/docs"));
    }

    [TestCase("Go to https://example.com.", "https://example.com")]
    [TestCase("(https://example.com/x)", "https://example.com/x")]
    [TestCase("see https://en.wikipedia.org/wiki/Fish_(disambiguation)).", "https://en.wikipedia.org/wiki/Fish_(disambiguation)")]
    [TestCase("<https://example.net/angle>", "https://example.net/angle")]
    [TestCase("\"https://example.com/q\"", "https://example.com/q")]
    [TestCase("https://example.com/a,b, then", "https://example.com/a,b")]
    public void Trims_trailing_punctuation_but_keeps_balanced_parentheses(string text, string expected)
    {
        Assert.That(Urls(text), Is.EqualTo(new[] { expected }));
    }

    [TestCase("mail me at user@www.example.net")]
    [TestCase("wwwexample.com is not a host")]
    [TestCase("https:// on its own")]
    [TestCase("http://localhostx")]
    public void Ignores_non_urls(string text)
    {
        Assert.That(Urls(text), Is.Empty);
    }

    [Test]
    public void Reports_positions_in_original_text()
    {
        const string text = "x https://example.com/a. y";
        var match = UrlFinder.Find(text).Single();
        Assert.That(text.Substring(match.Index, match.Length), Is.EqualTo("https://example.com/a"));
    }

    [TestCase("javascript:alert(1)")]
    [TestCase("file:///etc/passwd")]
    [TestCase("/relative/path")]
    [TestCase("#top")]
    public void ToNavigableUrl_rejects_non_link_schemes(string candidate)
    {
        Assert.That(UrlFinder.ToNavigableUrl(candidate), Is.Null);
    }

    [TestCase("mailto:someone@example.com")]
    [TestCase("https://example.com")]
    public void ToNavigableUrl_accepts_links(string candidate)
    {
        Assert.That(UrlFinder.ToNavigableUrl(candidate), Is.EqualTo(candidate));
    }
}
