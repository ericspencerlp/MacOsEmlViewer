using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace MyEmlViewer.Services;

/// <summary>Gets a file path from a drag &amp; drop (files dragged from Explorer).</summary>
internal static class DropFileReader
{
    public static async Task<string?> GetFilePathAsync(DropEventArgs e)
    {
        var args = e.PlatformArgs?.DragEventArgs;
        if (args is null || !args.DataView.Contains(StandardDataFormats.StorageItems))
            return null;

        // The data package is only guaranteed to stay readable across the await while we hold a deferral.
        var deferral = args.GetDeferral();
        try
        {
            var items = await args.DataView.GetStorageItemsAsync();
            return items.OfType<StorageFile>().Select(f => f.Path).FirstOrDefault(p => !string.IsNullOrEmpty(p));
        }
        finally
        {
            deferral.Complete();
        }
    }
}
