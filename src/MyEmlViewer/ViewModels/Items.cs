using System.Globalization;
using MyEmlViewer.Core;
using MyEmlViewer.Core.History;
using MyEmlViewer.Core.Rendering;

namespace MyEmlViewer.ViewModels;

/// <summary>A row in the Recent list.</summary>
public sealed class RecentItem(RecentFile file, int number, bool exists, bool isCurrent)
{
    public RecentFile File { get; } = file;
    public int Number { get; } = number;
    public bool Exists { get; } = exists;
    public bool IsCurrent { get; } = isCurrent;
    public string Path => File.Path;

    public string Title => File.Subject ?? File.FileName;

    public string Subtitle
    {
        get
        {
            var when = FormatWhen(File.LastOpened);
            var name = File.Subject is null ? null : File.FileName;
            var parts = new[] { Exists ? null : "Missing", name, when }.Where(p => p is not null);
            return string.Join(" · ", parts);
        }
    }

    public double Opacity => Exists ? 1.0 : 0.5;

    static string FormatWhen(DateTimeOffset opened)
    {
        var local = opened.ToLocalTime();
        var today = DateTime.Today;
        if (local.Date == today)
            return local.ToString("t", CultureInfo.CurrentCulture);
        if (local.Date == today.AddDays(-1))
            return "Yesterday";
        return local.ToString(local.Year == today.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.CurrentCulture);
    }
}

/// <summary>A row in the Links panel.</summary>
public sealed class LinkItem(LinkInfo link)
{
    public string Url { get; } = link.Url;
    public string? Text { get; } = link.Text;
    public bool HasText => !string.IsNullOrEmpty(Text);
}

/// <summary>An attachment chip under the headers.</summary>
public sealed class AttachmentItem(EmlAttachment attachment)
{
    public EmlAttachment Attachment { get; } = attachment;
    public string FileName => Attachment.FileName;
    public string SizeText => Attachment.SizeText;
}
