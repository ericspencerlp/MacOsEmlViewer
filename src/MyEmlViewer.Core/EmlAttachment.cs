namespace MyEmlViewer.Core;

/// <summary>A decoded attachment (or an inline part that the HTML body doesn't reference).</summary>
public sealed record EmlAttachment(string FileName, string ContentType, byte[] Content, string? ContentId, bool IsInline)
{
    public long Size => Content.LongLength;

    public string SizeText => FormatSize(Size);

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes / (1024d * 1024d):0.#} MB",
    };
}

public sealed class InvalidEmlException(string message, Exception? inner = null) : Exception(message, inner);
