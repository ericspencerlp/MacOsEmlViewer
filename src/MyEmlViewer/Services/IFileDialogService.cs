namespace MyEmlViewer.Services;

/// <summary>
/// Native open/save dialogs. MAUI's FilePicker can't start in a given folder (and has no save dialog),
/// and remembering the last folder is a requirement, so each platform implements this itself:
/// Platforms/Windows/FileDialogService.cs and Platforms/MacCatalyst/FileDialogService.cs.
/// </summary>
public interface IFileDialogService
{
    /// <summary>Shows an Open dialog for .eml files. Returns the chosen path, or null if cancelled.</summary>
    Task<string?> PickEmlFileAsync(string? initialFolder);

    /// <summary>Shows a Save dialog and writes <paramref name="content"/> to the chosen file. Returns its path, or null if cancelled.</summary>
    Task<string?> SaveFileAsync(string suggestedFileName, byte[] content, string? initialFolder);
}

public static class FileNames
{
    /// <summary>Makes an attachment name safe to use as a file name on both platforms.</summary>
    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var cleaned = new string(name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (cleaned.Length == 0)
            cleaned = "attachment";
        if (cleaned.Length <= 150)
            return cleaned;

        var extension = Path.GetExtension(cleaned);
        if (extension.Length is 0 or > 20)
            return cleaned[..150];
        return Path.GetFileNameWithoutExtension(cleaned)[..(150 - extension.Length)] + extension;
    }
}
