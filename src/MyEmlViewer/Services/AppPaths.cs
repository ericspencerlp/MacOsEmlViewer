namespace MyEmlViewer.Services;

/// <summary>Per-app folders for state and temporary files.</summary>
public static class AppPaths
{
    /// <summary>Settings/history and copies of dropped messages that only existed as temporary files.</summary>
    public static string DataFolder { get; } = Ensure(
#if MACCATALYST
        // Without the App Sandbox, FileSystem.AppDataDirectory is the user's shared ~/Library,
        // so use the conventional per-app folder inside it.
        Path.Combine(FileSystem.AppDataDirectory, "Application Support", AppInfo.Current.PackageName)
#else
        FileSystem.AppDataDirectory
#endif
    );

    /// <summary>Rendered pages, staged exports and other throw-away files.</summary>
    public static string CacheFolder { get; } = Ensure(
#if MACCATALYST
        Path.Combine(FileSystem.CacheDirectory, AppInfo.Current.PackageName)
#else
        FileSystem.CacheDirectory
#endif
    );

    /// <summary>True for files inside <see cref="DataFolder"/> or <see cref="CacheFolder"/>.</summary>
    public static bool IsInternal(string path)
    {
        var full = Path.GetFullPath(path);
        return full.StartsWith(DataFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
               full.StartsWith(CacheFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    static string Ensure(string folder)
    {
        Directory.CreateDirectory(folder);
        return Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
    }
}
