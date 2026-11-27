using Foundation;
using UIKit;
using UniformTypeIdentifiers;

namespace MyEmlViewer.Services;

/// <summary>
/// Open/Save panels via UIDocumentPickerViewController (shown as the native macOS panels under Catalyst).
/// Used instead of MAUI's FilePicker because it can start in a given folder (DirectoryUrl).
/// </summary>
public sealed class FileDialogService : IFileDialogService
{
    public Task<string?> PickEmlFileAsync(string? initialFolder)
    {
        var types = new List<UTType>();
        if (UTType.CreateFromExtension("eml") is { } eml)
            types.Add(eml);
        if (UTType.CreateFromIdentifier("public.email-message") is { } message)
            types.Add(message);
        if (types.Count == 0 && UTType.CreateFromIdentifier("public.data") is { } data)
            types.Add(data);

        // asCopy: false gives us the original file's URL rather than a temporary copy,
        // which is what the Recent list and "last folder" need.
        var picker = new UIDocumentPickerViewController(types.ToArray(), asCopy: false)
        {
            AllowsMultipleSelection = false,
            ShouldShowFileExtensions = true,
        };
        SetStartFolder(picker, initialFolder);
        return PresentAsync(picker);
    }

    public async Task<string?> SaveFileAsync(string suggestedFileName, byte[] content, string? initialFolder)
    {
        // UIKit has no "Save As" panel; the exporter copies an existing file to where the user chooses,
        // so write the attachment to a temporary folder first.
        var folder = Path.Combine(AppPaths.CacheFolder, "export", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, suggestedFileName);
        await File.WriteAllBytesAsync(temp, content);

        try
        {
            var picker = new UIDocumentPickerViewController([NSUrl.FromFilename(temp)], asCopy: true);
            SetStartFolder(picker, initialFolder);
            return await PresentAsync(picker);
        }
        finally
        {
            // A temp folder; failing to remove it mustn't turn a successful save into an error.
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static void SetStartFolder(UIDocumentPickerViewController picker, string? folder)
    {
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            picker.DirectoryUrl = new NSUrl(folder, isDir: true);
    }

    static Task<string?> PresentAsync(UIDocumentPickerViewController picker)
    {
        var tcs = new TaskCompletionSource<string?>();
        picker.DidPickDocumentAtUrls += (_, e) => tcs.TrySetResult(e.Urls.FirstOrDefault()?.Path);
        picker.WasCancelled += (_, _) => tcs.TrySetResult(null);

        // Throws if there is no window to present from.
        var presenter = Microsoft.Maui.ApplicationModel.Platform.GetCurrentUIViewController();
        presenter!.PresentViewController(picker, animated: true, completionHandler: null);
        return tcs.Task;
    }
}
