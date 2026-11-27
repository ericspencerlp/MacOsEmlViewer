using System.ComponentModel;
using MyEmlViewer.Core.Navigation;
using MyEmlViewer.Core.Rendering;
using MyEmlViewer.Services;
using MyEmlViewer.ViewModels;

namespace MyEmlViewer;

public partial class MainPage : ContentPage
{
    readonly MainViewModel _vm;
    readonly IDispatcherTimer _dropOverlayTimer;

    // Navigation bookkeeping for the body WebView (see NavigationPolicy).
    string? _expectedPageUrl; // the page we just asked the WebView to load
    string? _currentPageUrl;  // the page it is showing

    public MainPage(MainViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _vm = viewModel;
        _vm.PropertyChanged += OnViewModelPropertyChanged;

#if WINDOWS
        // The menu bar is for the macOS menu (and its ⌘ shortcuts). Windows keeps the toolbar-only UI;
        // its Ctrl shortcuts are registered in Platforms/Windows/PlatformHooks.cs.
        MenuBarItems.Clear();
#endif

        // DragLeave also fires when the pointer merely moves between child views, so hide the
        // overlay only if no DragOver follows shortly after.
        _dropOverlayTimer = Dispatcher.CreateTimer();
        _dropOverlayTimer.Interval = TimeSpan.FromMilliseconds(150);
        _dropOverlayTimer.IsRepeating = false;
        _dropOverlayTimer.Tick += (_, _) => DropOverlay.IsVisible = false;

        BodyView.HandlerChanged += (_, _) => PlatformHooks.ConfigureWebView(BodyView, url => _ = _vm.LaunchAsync(url));

        // A view rendered before the page existed (not normally the case, but cheap to handle).
        if (_vm.CurrentView is { } view)
            ShowView(view);
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        PlatformHooks.RegisterShortcuts(this, _vm);
    }

    void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.CurrentView):
                if (_vm.CurrentView is { } view)
                    ShowView(view);
                break;
            case nameof(MainViewModel.Document):
                if (Window is not null)
                    Window.Title = _vm.HasDocument ? $"{_vm.Subject} — EML Viewer" : "EML Viewer";
                break;
        }
    }

    void ShowView(RenderedView view)
    {
        try
        {
            var (source, expectedUrl) = PlatformHooks.CreateWebViewSource(view.Html);
            _expectedPageUrl = expectedUrl;
            BodyView.Source = source;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _vm.ShowStatus($"Couldn't display the message: {ex.Message}", isError: true);
        }
    }

    // ── Body WebView ────────────────────────────────────────────────────────────

    void OnBodyNavigating(object? sender, WebNavigatingEventArgs e)
    {
        var decision = NavigationPolicy.Decide(e.Url, _currentPageUrl, _expectedPageUrl);

        if (decision.Action == NavigationAction.Allow)
        {
            // Our page is loading: from now on only #fragment jumps within it are allowed
            // (a link like href="" must not reload or replace the message).
            if (NavigationPolicy.IsSameDocument(e.Url, _expectedPageUrl))
            {
                _currentPageUrl = e.Url;
                _expectedPageUrl = null;
            }
            return;
        }

        // Everything else is cancelled; the WebView only ever shows our rendered page.
        e.Cancel = true;

        switch (decision.Action)
        {
            case NavigationAction.OpenExternal:
                _ = _vm.LaunchAsync(decision.Argument!);
                break;
            case NavigationAction.CopyLink:
                _ = _vm.CopyAsync(decision.Argument!);
                break;
            case NavigationAction.OpenEmlFile:
                // A file dropped onto the body: the web engine tries to navigate to it.
                var path = decision.Argument!;
                Dispatcher.Dispatch(() => _ = _vm.OpenFileAsync(path));
                break;
        }
    }

    void OnBodyNavigated(object? sender, WebNavigatedEventArgs e)
    {
        if (e.Result == WebNavigationResult.Success)
            _currentPageUrl = e.Url;

        PlatformHooks.OnPageLoaded(BodyView);
    }

    // ── Drag & drop ─────────────────────────────────────────────────────────────

    void OnDragOver(object? sender, DragEventArgs e)
    {
        if (!PlatformHooks.IsFileDrag(e))
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }

        e.AcceptedOperation = DataPackageOperation.Copy;
        PlatformHooks.AcceptFileDrag(e);

        _dropOverlayTimer.Stop();
        DropOverlay.IsVisible = true;
    }

    void OnDragLeave(object? sender, DragEventArgs e)
    {
        _dropOverlayTimer.Stop();
        _dropOverlayTimer.Start();
    }

    // No pointer events are delivered while a drag is in progress, so pointer movement over the
    // overlay means the drag ended without a DragLeave (e.g. cancelled with Esc on the Mac).
    void OnDropOverlayPointerMoved(object? sender, PointerEventArgs e) => HideDropOverlay();

    void OnDropOverlayTapped(object? sender, TappedEventArgs e) => HideDropOverlay();

    void HideDropOverlay()
    {
        _dropOverlayTimer.Stop();
        DropOverlay.IsVisible = false;
    }

    async void OnDrop(object? sender, DropEventArgs e)
    {
        HideDropOverlay();
        e.Handled = true; // skip MAUI's built-in text/image drop handling

        string? path;
        try
        {
            // Must be called synchronously from the drop event: the platforms only guarantee access
            // to the dropped data while the event is being handled.
            path = await DropFileReader.GetFilePathAsync(e);
        }
        catch (Exception ex)
        {
            _vm.ShowStatus($"Couldn't read the dropped item: {ex.Message}", isError: true);
            return;
        }

        if (path is null)
        {
            _vm.ShowStatus("Drop an .eml file to open it.", isError: true);
            return;
        }

        await _vm.OpenFileAsync(path);
    }

    // ── List rows ───────────────────────────────────────────────────────────────

    // ── Row states ──────────────────────────────────────────────────────────────
    // A ListRow's background comes only from its "RowStates" group, set here: Current (the open file's Recent row),
    // Hovered, or Plain. On Mac, per-row pointer enter/exit events are sometimes missed (e.g. around a click), so
    // MAUI's automatic PointerOver left stale highlights; and a separate IsCurrent trigger fighting the hover state
    // over BackgroundColor could leave the old row blue. One decision point avoids both.

    VisualElement? _hoveredRow;

    void UpdateRowState(VisualElement row) =>
        VisualStateManager.GoToState(row,
            row.BindingContext is RecentItem { IsCurrent: true } ? "Current" :
            row == _hoveredRow ? "Hovered" : "Plain");

    void SetHoveredRow(VisualElement? row)
    {
        if (row == _hoveredRow)
            return;
        var previous = _hoveredRow;
        _hoveredRow = row;
        if (previous is not null)
            UpdateRowState(previous);
        if (row is not null)
            UpdateRowState(row);
    }

    // Rows get a new item when the Recent list is rebuilt (e.g. a different file became current).
    void OnRowBindingContextChanged(object? sender, EventArgs e)
    {
        if (sender is VisualElement row)
            UpdateRowState(row);
    }

    // Recent list: one recognizer on the whole list finds the row under the pointer on every move, so a missed
    // per-row event can't leave the wrong row highlighted.
    void OnRecentListPointerMoved(object? sender, PointerEventArgs e)
    {
        var point = e.GetPosition(RecentList);
        SetHoveredRow(point is { } p ? RecentList.Children.OfType<Border>().FirstOrDefault(row => row.Frame.Contains(p)) : null);
    }

    void OnRecentListPointerExited(object? sender, PointerEventArgs e) => SetHoveredRow(null);

    // Links list: a virtualized CollectionView whose rows can't be enumerated, so it uses per-row events.
    void OnRowPointerEntered(object? sender, PointerEventArgs e) => SetHoveredRow(sender as VisualElement);

    void OnRowPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender == _hoveredRow)
            SetHoveredRow(null);
    }

    static T? ContextOf<T>(object? sender) where T : class => (sender as BindableObject)?.BindingContext as T;

    async void OnRecentTapped(object? sender, TappedEventArgs e)
    {
        if (ContextOf<RecentItem>(sender) is { } item)
            await _vm.OpenRecentAsync(item);
    }

    async void OnRecentOpenClicked(object? sender, EventArgs e)
    {
        if (ContextOf<RecentItem>(sender) is { } item)
            await _vm.OpenRecentAsync(item);
    }

    async void OnRecentCopyPathClicked(object? sender, EventArgs e)
    {
        if (ContextOf<RecentItem>(sender) is { } item)
            await _vm.CopyAsync(item.Path, "Path");
    }

    void OnRecentRemoveClicked(object? sender, EventArgs e)
    {
        if (ContextOf<RecentItem>(sender) is { } item)
            _vm.RemoveRecent(item);
    }

    async void OnCopyLinkClicked(object? sender, EventArgs e)
    {
        if (ContextOf<LinkItem>(sender) is { } link)
            await _vm.CopyAsync(link.Url);
    }

    async void OnOpenLinkClicked(object? sender, EventArgs e)
    {
        if (ContextOf<LinkItem>(sender) is { } link)
            await _vm.LaunchAsync(link.Url);
    }

    async void OnSaveAttachmentClicked(object? sender, EventArgs e)
    {
        if (ContextOf<AttachmentItem>(sender) is { } attachment)
            await _vm.SaveAttachmentAsync(attachment);
    }
}
