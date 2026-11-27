using System.Text;
using MyEmlViewer.Core.Rendering;

namespace MyEmlViewer.Core.Tests;

public class EmlDocumentTests
{
    internal static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "samples", name);

    [Test]
    public async Task Loads_html_and_text_message_with_inline_image_and_attachment()
    {
        var doc = await EmlDocument.LoadAsync(Sample("digest-html-and-text.eml"));

        Assert.That(doc.Subject, Does.StartWith("Weekly digest ✉"));
        Assert.That(doc.From, Does.Contain("news@example.com"));
        Assert.That(doc.To, Does.Contain("eric@example.org"));
        Assert.That(doc.Cc, Does.Contain("team@example.org"));
        Assert.That(doc.Date, Is.Not.Null);
        Assert.That(doc.HasHtml, Is.True);
        Assert.That(doc.HasText, Is.True);
        Assert.That(doc.InlineResources, Has.Count.EqualTo(1), "the logo is available for cid: references");
        Assert.That(doc.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "release-notes.pdf" }),
            "the referenced inline logo isn't listed as an attachment");
        Assert.That(Encoding.ASCII.GetString(doc.Attachments[0].Content), Does.StartWith("%PDF"));
    }

    [Test]
    public async Task Loads_plain_text_only_message()
    {
        var doc = await EmlDocument.LoadAsync(Sample("plain-text-only.eml"));

        Assert.That(doc.HasHtml, Is.False);
        Assert.That(doc.HasText, Is.True);
        Assert.That(doc.TextBody, Does.Contain("https://github.com/example/project."));
        Assert.That(doc.From, Does.Contain("Jane Doe"));
        Assert.That(doc.Attachments, Is.Empty);
    }

    [Test]
    public async Task Lists_attachments_including_attached_messages()
    {
        var doc = await EmlDocument.LoadAsync(Sample("forward-with-attachments.eml"));

        Assert.That(doc.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "numbers.csv", "chart.png", "Original question.eml" }));
        var attached = doc.Attachments[2];
        Assert.That(attached.ContentType, Is.EqualTo("message/rfc822"));
        var nested = EmlDocument.Load(attached.Content, "nested.eml");
        Assert.That(nested.Subject, Is.EqualTo("Original question"));
    }

    [Test]
    public void Rejects_files_that_are_not_emails()
    {
        Assert.ThrowsAsync<InvalidEmlException>(() => EmlDocument.LoadAsync(Sample("not-an-email.eml")));
        Assert.Throws<InvalidEmlException>(() => EmlDocument.Load([], "empty.eml"));
        Assert.Throws<InvalidEmlException>(() => EmlDocument.Load([0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0], "binary.eml"));
    }

    [Test]
    public void Raw_source_can_be_truncated()
    {
        var doc = EmlDocument.Load(Encoding.ASCII.GetBytes("Subject: hi\r\nFrom: a@b.c\r\n\r\nbody text"), "x.eml");

        Assert.That(doc.GetRawSource(1000, out var truncated), Does.StartWith("Subject: hi"));
        Assert.That(truncated, Is.False);
        Assert.That(doc.GetRawSource(7, out truncated), Is.EqualTo("Subject"));
        Assert.That(truncated, Is.True);
    }

    [Test]
    public void Message_without_date_has_null_date()
    {
        var doc = EmlDocument.Load(Encoding.ASCII.GetBytes("Subject: hi\r\n\r\nbody"), "x.eml");
        Assert.That(doc.Date, Is.Null);
        Assert.That(ViewRenderer.Render(doc, BodyViewMode.Html).Mode, Is.EqualTo(BodyViewMode.Text), "falls back to text");
    }
}
