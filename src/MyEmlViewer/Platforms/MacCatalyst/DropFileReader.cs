using Foundation;

namespace MyEmlViewer.Services;

/// <summary>Gets a file path from a drag &amp; drop session (Finder, Mail, …).</summary>
internal static class DropFileReader
{
    public static async Task<string?> GetFilePathAsync(DropEventArgs e)
    {
        var provider = e.PlatformArgs?.DropSession?.Items.FirstOrDefault()?.ItemProvider;
        if (provider is null)
            return null;

        // Both loads are *started* right away, while UIKit is still delivering the drop – item-provider
        // loads requested after the drop has been handled aren't guaranteed to work.
        var types = provider.RegisteredTypeIdentifiers;
        var fileType = types.FirstOrDefault(t => t is not ("public.file-url" or "public.url")) ?? types.FirstOrDefault();
        var representation = fileType is null ? Task.FromResult<string?>(null) : LoadFileRepresentationAsync(provider, fileType);
        var fileUrl = provider.HasItemConformingTo("public.file-url") ? LoadFileUrlAsync(provider) : Task.FromResult<NSUrl?>(null);

        // A file representation opened in place (Finder) is the original file: best for the Recent list.
        var represented = await Try(representation);
        if (represented is not null && !AppPaths.IsInternal(represented))
            return represented;

        // Otherwise prefer the original file behind a file URL…
        if (await Try(fileUrl) is { } url && (url.FilePathUrl ?? url).Path is { } urlPath && File.Exists(urlPath))
        {
            if (represented is not null)
                TryDelete(represented); // the copy isn't needed after all
            return urlPath;
        }

        // …and fall back to our own copy (e.g. a message dragged out of Mail, which has no file on disk).
        return represented;
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static async Task<T?> Try<T>(Task<T?> task) where T : class
    {
        try
        {
            return await task;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static Task<NSUrl?> LoadFileUrlAsync(NSItemProvider provider)
    {
        var tcs = new TaskCompletionSource<NSUrl?>();
        provider.LoadItem("public.file-url", null, (item, error) =>
        {
            tcs.TrySetResult(item switch
            {
                NSUrl url => url,
                NSData data => NSUrl.FromString(System.Text.Encoding.UTF8.GetString(data.ToArray()).TrimEnd('\0')),
                _ => null,
            });
        });
        return tcs.Task;
    }

    static Task<string?> LoadFileRepresentationAsync(NSItemProvider provider, string typeIdentifier)
    {
        var tcs = new TaskCompletionSource<string?>();
        provider.LoadInPlaceFileRepresentation(typeIdentifier, (url, isInPlace, error) =>
        {
            try
            {
                if (url?.Path is not { } path)
                {
                    tcs.TrySetResult(null);
                    return;
                }

                if (isInPlace)
                {
                    tcs.TrySetResult(path);
                    return;
                }

                // Not in place: this is a temporary copy that is deleted when the callback returns,
                // so keep our own copy (in the app's data folder) that the Recent list can point to.
                var folder = Path.Combine(AppPaths.DataFolder, "Dropped");
                Directory.CreateDirectory(folder);
                var name = Path.GetFileNameWithoutExtension(path);
                var extension = Path.GetExtension(path);
                var destination = Path.Combine(folder, name + extension);
                for (var i = 2; File.Exists(destination); i++)
                    destination = Path.Combine(folder, $"{name} ({i}){extension}");

                File.Copy(path, destination);
                tcs.TrySetResult(destination);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }
}
