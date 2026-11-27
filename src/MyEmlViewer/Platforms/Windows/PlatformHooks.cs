using System.Text;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using MyEmlViewer.Core.Navigation;
using MyEmlViewer.Core.Rendering;
using MyEmlViewer.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace MyEmlViewer.Services;

/// <summary>Windows specifics used by MainPage (the Mac version lives in Platforms/MacCatalyst).</summary>
internal static class PlatformHooks
{
    // One folder per process, so two running instances don't delete each other's pages.
    static readonly string RenderFolder = CreateRenderFolder();
    static string? s_lastRenderFile;

    /// <summary>
    /// MAUI loads HtmlWebViewSource with WebView2's NavigateToString, which is limited to 2 MB – easily
    /// exceeded once inline images are embedded as data: URIs – so each page is written to a file and
    /// loaded from http://emlviewer.example/, a virtual host WebView2 maps to that folder (see Configure).
    /// Using a virtual http host rather than a file:// URL also means a "//host/x" or "\\host\x" reference
    /// in an e-mail can never become a Windows file-share (UNC) request.
    /// </summary>
    public static (WebViewSource Source, string Url) CreateWebViewSource(string html)
    {
        var name = $"view-{Guid.NewGuid():N}.html";
        Directory.CreateDirectory(RenderFolder); // in case another instance's clean-up removed it
        File.WriteAllText(Path.Combine(RenderFolder, name), html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        TryDeleteFile(s_lastRenderFile);
        s_lastRenderFile = Path.Combine(RenderFolder, name);

        var url = $"http://{NavigationPolicy.RenderHost}/{name}";
        return (new UrlWebViewSource { Url = url }, url);
    }

    static string CreateRenderFolder()
    {
        var root = Path.Combine(AppPaths.CacheFolder, "render");

        // Clean up after previous runs (folders of other running instances are recent, so they're kept).
        if (Directory.Exists(root))
        {
            foreach (var old in Directory.GetDirectories(root))
            {
                if (Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1))
                    TryDeleteFolder(old);
            }
        }

        var folder = Path.Combine(root, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        TryDeleteFolder(folder); // a previous process with the same id
        Directory.CreateDirectory(folder);
        return folder;
    }

    public static void ConfigureWebView(WebView webView, Action<string> openExternal)
    {
        if (webView.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.WebView2 webView2)
            return;

        if (webView2.CoreWebView2 is { } core)
            Configure(core, openExternal);
        else
            webView2.CoreWebView2Initialized += (sender, _) =>
            {
                if (sender.CoreWebView2 is { } initialized)
                    Configure(initialized, openExternal);
            };
    }

    static void Configure(CoreWebView2 core, Action<string> openExternal)
    {
        // Serve rendered pages from http://emlviewer.example/ (CoreWebView2Initialized fires before the first navigation).
        core.SetVirtualHostNameToFolderMapping(NavigationPolicy.RenderHost, RenderFolder, CoreWebView2HostResourceAccessKind.Deny);

        // Ctrl+click, middle-click and "Open link in new window" would otherwise open a WebView2 popup window.
        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            if (UrlFinder.ToNavigableUrl(args.Uri) is { } url)
                openExternal(url);
        };

        // The status bar (bottom-left, on hover) shows a link's real target – useful for e-mail – so leave it on.
        core.Settings.IsStatusBarEnabled = true;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false;
#endif
    }

    public static void OnPageLoaded(WebView webView)
    {
    }

    /// <summary>Ctrl+O / Ctrl+1-3 / Ctrl+L. (On the Mac these come from the menu bar in MainPage.xaml.)</summary>
    public static void RegisterShortcuts(Page page, MainViewModel viewModel)
    {
        if (page.Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element || element.KeyboardAccelerators.Count > 0)
            return;

        element.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Add(VirtualKey.O, () => viewModel.OpenFileCommand.Execute(null));
        Add(VirtualKey.Number1, () => viewModel.SetViewModeCommand.Execute(nameof(BodyViewMode.Html)));
        Add(VirtualKey.Number2, () => viewModel.SetViewModeCommand.Execute(nameof(BodyViewMode.Text)));
        Add(VirtualKey.Number3, () => viewModel.SetViewModeCommand.Execute(nameof(BodyViewMode.Source)));
        Add(VirtualKey.L, () => viewModel.ToggleLinksPanelCommand.Execute(null));

        void Add(VirtualKey key, Action action)
        {
            // Fully qualified: MAUI also has a KeyboardAccelerator type (Microsoft.Maui.Controls is a global using).
            var accelerator = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = VirtualKeyModifiers.Control };
            accelerator.Invoked += (_, args) =>
            {
                args.Handled = true;
                action();
            };
            element.KeyboardAccelerators.Add(accelerator);
        }
    }

    public static bool IsFileDrag(DragEventArgs e) =>
        e.PlatformArgs?.DragEventArgs.DataView.Contains(StandardDataFormats.StorageItems) == true;

    public static void AcceptFileDrag(DragEventArgs e)
    {
        if (e.PlatformArgs?.DragEventArgs.DragUIOverride is { } ui)
        {
            ui.Caption = "Open";
            ui.IsCaptionVisible = true;
        }
    }

    static void TryDeleteFile(string? path)
    {
        try
        {
            if (path is not null)
                File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static void TryDeleteFolder(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
