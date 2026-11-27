using MyEmlViewer.Core.Rendering;

namespace MyEmlViewer.Core.Tests;

public class HtmlToPlainTextTests
{
    [Test]
    public void Keeps_link_targets_next_to_their_text()
    {
        var text = HtmlToPlainText.Convert("""<p>Track it <a href="https://t.example.com/p/1">here</a>.</p><p><a href="https://same.example.com">https://same.example.com</a></p>""");

        Assert.That(text, Does.Contain("Track it here <https://t.example.com/p/1>."));
        Assert.That(text, Does.Contain("https://same.example.com"));
        Assert.That(text, Does.Not.Contain("<https://same.example.com>"), "URL isn't repeated when it is the text");
    }

    [Test]
    public void Image_only_links_show_the_target()
    {
        var text = HtmlToPlainText.Convert("""<a href="https://promo.example.com"><img src="x.png"></a>""");
        Assert.That(text, Is.EqualTo("<https://promo.example.com>"));
    }

    [Test]
    public void Skips_head_style_and_script()
    {
        var text = HtmlToPlainText.Convert("<html><head><title>T</title><style>p{color:red}</style></head><body><script>var x;</script><p>Body</p></body></html>");
        Assert.That(text, Is.EqualTo("Body"));
    }

    [Test]
    public void Produces_block_structure()
    {
        var text = HtmlToPlainText.Convert("<h1>Title</h1><p>One   two\nthree</p><ul><li>A</li><li>B</li></ul><table><tr><td>x</td><td>y</td></tr></table>line<br>break");
        Assert.That(text, Is.EqualTo("Title\n\nOne two three\n\n• A\n• B\nx  y\n\nline\nbreak"));
    }

    [Test]
    public void Decodes_entities_and_preserves_pre()
    {
        var text = HtmlToPlainText.Convert("<p>a &amp; b &lt;c&gt;</p><pre>  indented\n    code</pre>");
        Assert.That(text, Does.Contain("a & b <c>"));
        Assert.That(text, Does.Contain("  indented\n    code"));
    }
}
