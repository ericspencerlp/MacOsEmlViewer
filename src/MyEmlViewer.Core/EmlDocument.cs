using System.Text;
using MimeKit;
using MimeKit.Tnef;

namespace MyEmlViewer.Core;

/// <summary>
/// A parsed .eml file: the headers we display, the text/HTML bodies, attachments and the
/// inline (cid:) resources needed to render the HTML body.
/// </summary>
public sealed class EmlDocument
{
    readonly byte[] _rawBytes;

    EmlDocument(string filePath, byte[] rawBytes)
    {
        FilePath = filePath;
        _rawBytes = rawBytes;
    }

    public string FilePath { get; }
    public string FileName => Path.GetFileName(FilePath);
    public long FileSize => _rawBytes.LongLength;

    public string Subject { get; private init; } = "";
    public string From { get; private init; } = "";
    public string To { get; private init; } = "";
    public string Cc { get; private init; } = "";
    public DateTimeOffset? Date { get; private init; }

    public string? HtmlBody { get; private init; }
    public string? TextBody { get; private init; }
    public bool HasHtml => !string.IsNullOrWhiteSpace(HtmlBody);
    public bool HasText => !string.IsNullOrWhiteSpace(TextBody);

    public IReadOnlyList<EmlAttachment> Attachments { get; private init; } = [];

    /// <summary>Inline parts keyed by Content-ID (without angle brackets), used to resolve cid: URLs.</summary>
    internal IReadOnlyDictionary<string, InlineResource> InlineResources { get; private init; }
        = new Dictionary<string, InlineResource>();

    public static async Task<EmlDocument> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return Load(bytes, path);
    }

    /// <summary>Parses EML content. <paramref name="path"/> is only used for display/history.</summary>
    public static EmlDocument Load(byte[] content, string path)
    {
        if (content.Length == 0)
            throw new InvalidEmlException("The file is empty.");

        MimeMessage message;
        try
        {
            using var stream = new MemoryStream(content, writable: false);
            message = MimeMessage.Load(stream);
        }
        catch (FormatException ex)
        {
            throw new InvalidEmlException("The file could not be parsed as a MIME message.", ex);
        }

        using (message)
        {
            if (!LooksLikeEmail(message))
                throw new InvalidEmlException("The file doesn't contain any email headers.");

            var html = message.HtmlBody;
            var text = message.TextBody;
            var inline = new Dictionary<string, InlineResource>(StringComparer.OrdinalIgnoreCase);
            var attachments = new List<EmlAttachment>();

            CollectParts(message.BodyParts, inline, attachments, ref html, ref text);

            // Parts the HTML actually references by cid: (inline images) are shown in the body, so they
            // aren't listed again – whatever their Content-Disposition says, as senders are inconsistent
            // about it. Anything else, including unreferenced inline parts, is listed.
            var listed = attachments
                .Where(a => !(a.ContentId is { } cid && html is not null && ReferencesCid(html, cid)))
                .ToList();

            return new EmlDocument(path, content)
            {
                Subject = message.Subject ?? "",
                From = message.From.ToString(),
                To = message.To.ToString(),
                Cc = message.Cc.ToString(),
                Date = message.Headers.Contains(HeaderId.Date) ? message.Date : null,
                HtmlBody = html,
                TextBody = text,
                Attachments = listed,
                InlineResources = inline,
            };
        }
    }

    /// <summary>The raw message source decoded as UTF-8, capped at <paramref name="maxChars"/>.</summary>
    public string GetRawSource(int maxChars, out bool truncated)
    {
        // Headers are 7-bit by spec; 8-bit bodies are almost always UTF-8 in practice. This is a
        // "show me the bytes" view, so a lossy decode of the odd legacy charset is acceptable.
        var text = Encoding.UTF8.GetString(_rawBytes);
        truncated = text.Length > maxChars;
        return truncated ? text[..maxChars] : text;
    }

    static bool LooksLikeEmail(MimeMessage m)
    {
        var h = m.Headers;
        return h.Count > 0 && (
            h.Contains(HeaderId.From) || h.Contains(HeaderId.To) || h.Contains(HeaderId.Subject) ||
            h.Contains(HeaderId.Date) || h.Contains(HeaderId.MessageId) || h.Contains(HeaderId.MimeVersion) ||
            h.Contains(HeaderId.Received) || h.Contains(HeaderId.Sender));
    }

    static bool ReferencesCid(string html, string contentId) =>
        html.Contains("cid:" + contentId, StringComparison.OrdinalIgnoreCase) ||
        html.Contains("cid:" + Uri.EscapeDataString(contentId), StringComparison.OrdinalIgnoreCase);

    static void CollectParts(
        IEnumerable<MimeEntity> parts,
        Dictionary<string, InlineResource> inline,
        List<EmlAttachment> attachments,
        ref string? html,
        ref string? text)
    {
        foreach (var entity in parts)
        {
            switch (entity)
            {
                case TnefPart tnef:
                    CollectTnef(tnef, inline, attachments, ref html, ref text);
                    break;

                case MessagePart messagePart when messagePart.Message is { } attached:
                {
                    using var ms = new MemoryStream();
                    attached.WriteTo(ms);
                    var name = messagePart.ContentDisposition?.FileName
                               ?? (string.IsNullOrWhiteSpace(attached.Subject) ? "attached message" : attached.Subject) + ".eml";
                    attachments.Add(new EmlAttachment(name, "message/rfc822", ms.ToArray(), null, false));
                    break;
                }

                case TextPart textPart when !textPart.IsAttachment && (textPart.IsHtml || textPart.IsPlain):
                    // One of the message bodies (or an alternative of one) – not an attachment.
                    break;

                case MimePart part:
                {
                    var content = Decode(part);
                    var contentId = string.IsNullOrWhiteSpace(part.ContentId) ? null : part.ContentId.Trim();
                    if (contentId is not null)
                        inline.TryAdd(contentId, new InlineResource(part.ContentType.MimeType, content));

                    var name = part.FileName;
                    if (string.IsNullOrWhiteSpace(name))
                        name = $"attachment-{attachments.Count + 1}{GuessExtension(part.ContentType)}";

                    attachments.Add(new EmlAttachment(name, part.ContentType.MimeType, content, contentId, !part.IsAttachment));
                    break;
                }
            }
        }
    }

    static void CollectTnef(
        TnefPart tnef,
        Dictionary<string, InlineResource> inline,
        List<EmlAttachment> attachments,
        ref string? html,
        ref string? text)
    {
        try
        {
            // winmail.dat: Outlook's container format. Pull out its body and attachments.
            using var converted = tnef.ConvertToMessage();
            html ??= converted.HtmlBody;
            text ??= converted.TextBody;
            CollectParts(converted.BodyParts, inline, attachments, ref html, ref text);
        }
        catch (Exception)
        {
            attachments.Add(new EmlAttachment(tnef.FileName ?? "winmail.dat", tnef.ContentType.MimeType, Decode(tnef), null, false));
        }
    }

    static byte[] Decode(MimePart part)
    {
        if (part.Content is null)
            return [];
        using var ms = new MemoryStream();
        part.Content.DecodeTo(ms);
        return ms.ToArray();
    }

    static string GuessExtension(ContentType type) => type.MimeType.ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        "image/svg+xml" => ".svg",
        "application/pdf" => ".pdf",
        "text/calendar" => ".ics",
        "text/csv" => ".csv",
        "text/plain" => ".txt",
        "text/html" => ".html",
        "application/zip" => ".zip",
        "text/rtf" or "application/rtf" => ".rtf",
        _ => ".bin",
    };
}

public sealed record InlineResource(string MimeType, byte[] Content);
