using MyEmlViewer.Core.Rendering;

namespace MyEmlViewer.Core.Navigation;

public enum NavigationAction
{
    /// <summary>Let the WebView load it (our own page).</summary>
    Allow,
    /// <summary>Cancel and do nothing.</summary>
    Block,
    /// <summary>Cancel and open <see cref="NavigationDecision.Argument"/> in the default browser / mail app.</summary>
    OpenExternal,
    /// <summary>Cancel and copy <see cref="NavigationDecision.Argument"/> to the clipboard.</summary>
    CopyLink,
    /// <summary>Cancel and open the .eml file at <see cref="NavigationDecision.Argument"/> in the viewer (a file dropped on the body).</summary>
    OpenEmlFile,
}

public readonly record struct NavigationDecision(NavigationAction Action, string? Argument = null);

/// <summary>
/// Decides what to do with every navigation the body WebView attempts. The WebView never leaves
/// the rendered message: links go to the system browser, and our page script's
/// <c>emlviewer://copy|open?u=…</c> requests are turned into app actions.
/// </summary>
public static class NavigationPolicy
{
    /// <summary>
    /// Virtual host the Windows app serves rendered pages from (WebView2 maps it to a local folder).
    /// Serving from http rather than file:// keeps protocol-relative / UNC references in an e-mail
    /// from turning into file-share requests. The .example TLD can never be a real site.
    /// </summary>
    public const string RenderHost = "emlviewer.example";

    /// <param name="url">The URL being navigated to.</param>
    /// <param name="currentPageUrl">The URL of the page currently shown, if known (#fragment jumps within it are allowed).</param>
    /// <param name="expectedPageUrl">The URL of the page the app itself has just asked the WebView to load, if any.</param>
    public static NavigationDecision Decide(string? url, string? currentPageUrl, string? expectedPageUrl)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return new(NavigationAction.Block);

        if (IsSameDocument(uri, expectedPageUrl))
            return new(NavigationAction.Allow);

        // Only a jump to an anchor within the current page; anything else at that URL (e.g. href="")
        // would replace the message.
        if (uri.Fragment.Length > 1 && IsSameDocument(uri, currentPageUrl))
            return new(NavigationAction.Allow);

        switch (uri.Scheme.ToLowerInvariant())
        {
            case "http" or "https" or "ftp":
                // Relative links resolve against our own page's host: nothing to open.
                // ("appdir" is the host MAUI's Windows WebView maps to the app folder.)
                if (uri.Host.Equals(RenderHost, StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.Equals("appdir", StringComparison.OrdinalIgnoreCase))
                    return new(NavigationAction.Block);
                return new(NavigationAction.OpenExternal, url);

            case "mailto":
                return new(NavigationAction.OpenExternal, url);

            case PageTemplate.ActionScheme:
                return DecideAction(uri);

            case "file":
                return uri.LocalPath.EndsWith(".eml", StringComparison.OrdinalIgnoreCase)
                    ? new(NavigationAction.OpenEmlFile, uri.LocalPath)
                    : new(NavigationAction.Block);

            case "about":
                return uri.AbsoluteUri.Equals("about:blank", StringComparison.OrdinalIgnoreCase)
                    ? new(NavigationAction.Allow)
                    : new(NavigationAction.Block);

            default:
                // javascript:, data:, tel:, cid:, custom app schemes, …
                return new(NavigationAction.Block);
        }
    }

    static NavigationDecision DecideAction(Uri uri)
    {
        var target = GetQueryValue(uri.Query, "u");
        if (target is null || UrlFinder.ToNavigableUrl(target) is not { } link)
            return new(NavigationAction.Block);

        return uri.Host.ToLowerInvariant() switch
        {
            "copy" => new(NavigationAction.CopyLink, link),
            "open" => new(NavigationAction.OpenExternal, link),
            _ => new(NavigationAction.Block),
        };
    }

    /// <summary>True if both URLs are the same document, ignoring the #fragment (and http vs https).</summary>
    public static bool IsSameDocument(string? url, string? other) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsSameDocument(uri, other);

    static bool IsSameDocument(Uri uri, string? other)
    {
        if (other is null || !Uri.TryCreate(other, UriKind.Absolute, out var otherUri))
            return false;

        static bool IsWeb(Uri u) => u.Scheme is "http" or "https";
        if (!string.Equals(uri.Scheme, otherUri.Scheme, StringComparison.OrdinalIgnoreCase) && !(IsWeb(uri) && IsWeb(otherUri)))
            return false;

        return Uri.Compare(uri, otherUri, UriComponents.Host | UriComponents.Path | UriComponents.Query,
            UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
    }

    static string? GetQueryValue(string query, string key)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var name = eq < 0 ? pair : pair[..eq];
            if (name.Equals(key, StringComparison.Ordinal))
                return eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return null;
    }
}
