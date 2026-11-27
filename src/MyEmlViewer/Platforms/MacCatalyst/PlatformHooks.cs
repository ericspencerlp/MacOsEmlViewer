using Foundation;
using MyEmlViewer.ViewModels;
using UIKit;

namespace MyEmlViewer.Services;

/// <summary>Mac Catalyst specifics used by MainPage (the Windows version lives in Platforms/Windows).</summary>
internal static class PlatformHooks
{
    /// <summary>
    /// MAUI loads HtmlWebViewSource with LoadSimulatedRequest(new NSUrl(BaseUrl, isDir: true), html); that base URL
    /// is the URL the WebView reports for the page. Giving each page its own (never read from disk) base
    /// lets MainPage tell "our new page is loading" apart from "a link points back at the page".
    /// </summary>
    public static (WebViewSource Source, string Url) CreateWebViewSource(string html)
    {
        var basePath = Path.Combine(NSBundle.MainBundle.BundlePath, $"view-{Guid.NewGuid():N}");
        var url = new NSUrl(basePath, true).AbsoluteString ?? "";
        return (new HtmlWebViewSource { Html = html, BaseUrl = basePath }, url);
    }

    public static void ConfigureWebView(WebView webView, Action<string> openExternal) => RemoveWebKitDropHandling(webView);

    public static void OnPageLoaded(WebView webView) => RemoveWebKitDropHandling(webView);

    /// <summary>Nothing to do: the ⌘ shortcuts come from the menu bar defined in MainPage.xaml.</summary>
    public static void RegisterShortcuts(Page page, MainViewModel viewModel)
    {
    }

    /// <summary>
    /// Only drags from other apps (Finder, Mail, …); a link or text dragged within this window isn't a file.
    /// DropFileReader works out whether a file can actually be read from the drop.
    /// </summary>
    public static bool IsFileDrag(DragEventArgs e) => e.PlatformArgs?.DropSession.LocalDragSession is null;

    public static void AcceptFileDrag(DragEventArgs e) =>
        e.PlatformArgs?.SetDropProposal(new UIDropProposal(UIDropOperation.Copy));

    /// <summary>
    /// WKWebView installs its own UIDropInteraction, which would swallow files dropped on the message body.
    /// Removing it lets UIKit pass the drop up to the page's DropGestureRecognizer (on the root grid).
    /// Dropping content *into* the e-mail isn't something a viewer needs.
    /// </summary>
    static void RemoveWebKitDropHandling(WebView webView)
    {
        if (webView.Handler?.PlatformView is UIView view)
            Strip(view);

        static void Strip(UIView view)
        {
            foreach (var interaction in view.Interactions.OfType<UIDropInteraction>().ToArray())
                view.RemoveInteraction(interaction);
            foreach (var subview in view.Subviews)
                Strip(subview);
        }
    }
}
