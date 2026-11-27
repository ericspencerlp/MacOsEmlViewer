using System.Runtime.InteropServices;

namespace MyEmlViewer.Services;

/// <summary>
/// Open/Save dialogs through the shell's IFileOpenDialog / IFileSaveDialog COM API.
/// The WinRT FileOpenPicker (what MAUI's FilePicker uses) can only start in a handful of known
/// locations, while IFileDialog.SetFolder can start in any folder – needed to remember the last folder.
/// </summary>
public sealed class FileDialogService : IFileDialogService
{
    const int ErrorCancelled = unchecked((int)0x800704C7); // HRESULT_FROM_WIN32(ERROR_CANCELLED)

    public Task<string?> PickEmlFileAsync(string? initialFolder)
    {
        var path = Show(
            save: false,
            title: "Open Email Message",
            initialFolder,
            fileName: null,
            filters: [("Email messages (*.eml)", "*.eml"), ("All files (*.*)", "*.*")],
            defaultExtension: null);
        return Task.FromResult(path);
    }

    public async Task<string?> SaveFileAsync(string suggestedFileName, byte[] content, string? initialFolder)
    {
        var extension = Path.GetExtension(suggestedFileName).TrimStart('.');
        var filters = new List<(string, string)>();
        if (extension.Length > 0)
            filters.Add(($"{extension.ToUpperInvariant()} file (*.{extension})", $"*.{extension}"));
        filters.Add(("All files (*.*)", "*.*"));

        var path = Show(
            save: true,
            title: "Save Attachment",
            initialFolder,
            suggestedFileName,
            filters,
            defaultExtension: extension.Length > 0 ? extension : null);

        if (path is null)
            return null;

        await File.WriteAllBytesAsync(path, content);
        return path;
    }

    static string? Show(
        bool save,
        string title,
        string? initialFolder,
        string? fileName,
        IReadOnlyList<(string Name, string Spec)> filters,
        string? defaultExtension)
    {
        var dialog = (IFileDialog)(save ? new FileSaveDialogCoClass() : (object)new FileOpenDialogCoClass());
        try
        {
            dialog.GetOptions(out var options);
            options |= FOS.FORCEFILESYSTEM | FOS.PATHMUSTEXIST | FOS.NOCHANGEDIR;
            options |= save ? FOS.OVERWRITEPROMPT : FOS.FILEMUSTEXIST;
            dialog.SetOptions(options);
            dialog.SetTitle(title);

            var specs = filters.Select(f => new COMDLG_FILTERSPEC { pszName = f.Name, pszSpec = f.Spec }).ToArray();
            dialog.SetFileTypes((uint)specs.Length, specs);
            dialog.SetFileTypeIndex(1);

            if (defaultExtension is not null)
                dialog.SetDefaultExtension(defaultExtension);
            if (fileName is not null)
                dialog.SetFileName(fileName);

            if (!string.IsNullOrEmpty(initialFolder) && Directory.Exists(initialFolder))
            {
                var iid = typeof(IShellItem).GUID;
                if (SHCreateItemFromParsingName(initialFolder, IntPtr.Zero, ref iid, out var folder) == 0 && folder is not null)
                {
                    dialog.SetFolder(folder); // SetFolder (unlike SetDefaultFolder) always wins over the shell's own memory
                    Marshal.ReleaseComObject(folder);
                }
            }

            var hr = dialog.Show(GetWindowHandle());
            if (hr == ErrorCancelled)
                return null;
            Marshal.ThrowExceptionForHR(hr);

            dialog.GetResult(out var item);
            try
            {
                item.GetDisplayName(SIGDN.FILESYSPATH, out var path);
                return path;
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(dialog);
        }
    }

    static IntPtr GetWindowHandle()
    {
        var window = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        return window is null ? IntPtr.Zero : WinRT.Interop.WindowNative.GetWindowHandle(window);
    }

    // ── COM interop (shobjidl_core.h) ──────────────────────────────────────────

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem? ppv);

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    class FileOpenDialogCoClass { }

    [ComImport, Guid("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B")]
    class FileSaveDialogCoClass { }

    [Flags]
    enum FOS : uint
    {
        OVERWRITEPROMPT = 0x00000002,
        NOCHANGEDIR = 0x00000008,
        FORCEFILESYSTEM = 0x00000040,
        PATHMUSTEXIST = 0x00000800,
        FILEMUSTEXIST = 0x00001000,
    }

    enum SIGDN : uint
    {
        FILESYSPATH = 0x80058000,
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct COMDLG_FILTERSPEC
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pszName;
        [MarshalAs(UnmanagedType.LPWStr)] public string pszSpec;
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(SIGDN sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    // IFileDialog (which derives from IModalWindow, hence Show first). Methods must stay in vtable order.
    [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr hwndOwner);
        void SetFileTypes(uint cFileTypes, [MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(FOS fos);
        void GetOptions(out FOS pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
    }
}
