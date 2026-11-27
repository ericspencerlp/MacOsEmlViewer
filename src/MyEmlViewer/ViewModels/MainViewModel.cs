using System.Globalization;
using System.Windows.Input;
using MyEmlViewer.Core;
using MyEmlViewer.Core.History;
using MyEmlViewer.Core.Rendering;
using MyEmlViewer.Services;

namespace MyEmlViewer.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    readonly AppStateStore _state;
    readonly IFileDialogService _dialogs;
    readonly Dictionary<BodyViewMode, RenderedView> _renderCache = [];

    EmlDocument? _document;
    RenderedView? _currentView;
    IReadOnlyList<LinkItem> _links = [];
    IReadOnlyList<AttachmentItem> _attachments = [];
    IReadOnlyList<RecentItem> _recentFiles = [];
    bool _isLoading;
    bool _isLinksPanelVisible = true;
    string? _statusMessage;
    bool _isStatusError;
    CancellationTokenSource? _statusCts;
    (string Url, DateTime At) _lastLaunch;

    public MainViewModel(AppStateStore state, IFileDialogService dialogs)
    {
        _state = state;
        _dialogs = dialogs;

        OpenFileCommand = new Command(async () => await PickAndOpenAsync());
        SetViewModeCommand = new Command<string>(async mode => await SetViewModeAsync(Enum.Parse<BodyViewMode>(mode)));
        ToggleLinksPanelCommand = new Command(() => IsLinksPanelVisible = !IsLinksPanelVisible);
        CopyAllLinksCommand = new Command(async () => await CopyAllLinksAsync());
        ClearRecentCommand = new Command(ClearRecent);

        RefreshRecent();
    }

    // ── Commands ────────────────────────────────────────────────────────────────

    public ICommand OpenFileCommand { get; }
    public ICommand SetViewModeCommand { get; }
    public ICommand ToggleLinksPanelCommand { get; }
    public ICommand CopyAllLinksCommand { get; }
    public ICommand ClearRecentCommand { get; }

    // ── Document / headers ──────────────────────────────────────────────────────

    public EmlDocument? Document
    {
        get => _document;
        private set
        {
            if (!SetProperty(ref _document, value))
                return;
            foreach (var name in new[]
                     {
                         nameof(HasDocument), nameof(IsEmpty), nameof(Subject), nameof(From), nameof(To), nameof(HasTo),
                         nameof(Cc), nameof(HasCc), nameof(DateText), nameof(HasDate), nameof(FileName), nameof(FilePath),
                         nameof(IsHtmlAvailable),
                     })
                OnPropertyChanged(name);
        }
    }

    public bool HasDocument => Document is not null;
    public bool IsEmpty => Document is null;
    public string Subject => Document is null ? "" : string.IsNullOrWhiteSpace(Document.Subject) ? "(no subject)" : Document.Subject;
    public string From => Document?.From ?? "";
    public string To => Document?.To ?? "";
    public bool HasTo => !string.IsNullOrEmpty(To);
    public string Cc => Document?.Cc ?? "";
    public bool HasCc => !string.IsNullOrEmpty(Cc);
    public string DateText => Document?.Date?.ToLocalTime().ToString("f", CultureInfo.CurrentCulture) ?? "";
    public bool HasDate => !string.IsNullOrEmpty(DateText);
    public string FileName => Document?.FileName ?? "";
    public string FilePath => Document?.FilePath ?? "";

    /// <summary>ApplicationDisplayVersion and ApplicationVersion (the build number) from the project file, shown in the status bar.</summary>
    public string VersionText { get; } = $"v{AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})";

    // ── Body view ───────────────────────────────────────────────────────────────

    public bool IsHtmlAvailable => Document?.HasHtml == true;

    /// <summary>The page currently shown in the body WebView (MainPage loads it when this changes).</summary>
    public RenderedView? CurrentView
    {
        get => _currentView;
        private set
        {
            if (!SetProperty(ref _currentView, value))
                return;
            foreach (var name in new[]
                     {
                         nameof(IsHtmlMode), nameof(IsTextMode), nameof(IsSourceMode), nameof(Notice), nameof(HasNotice),
                         nameof(LinksEmptyText),
                     })
                OnPropertyChanged(name);
        }
    }

    public bool IsHtmlMode => CurrentView?.Mode == BodyViewMode.Html;
    public bool IsTextMode => CurrentView?.Mode == BodyViewMode.Text;
    public bool IsSourceMode => CurrentView?.Mode == BodyViewMode.Source;
    public string? Notice => CurrentView?.Notice;
    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    // ── Links ───────────────────────────────────────────────────────────────────

    public IReadOnlyList<LinkItem> Links
    {
        get => _links;
        private set
        {
            if (!SetProperty(ref _links, value))
                return;
            OnPropertyChanged(nameof(LinksButtonText));
            OnPropertyChanged(nameof(LinksHeader));
            OnPropertyChanged(nameof(HasLinks));
        }
    }

    public bool HasLinks => Links.Count > 0;
    public string LinksButtonText => HasDocument ? $"Links ({Links.Count})" : "Links";
    public string LinksHeader => Links.Count == 1 ? "1 LINK" : $"{Links.Count} LINKS";
    public string LinksEmptyText => IsSourceMode
        ? "Links aren't detected in the raw source. Switch to HTML or Text."
        : HasDocument ? "No links in this view." : "Open a message to see its links.";

    public bool IsLinksPanelVisible
    {
        get => _isLinksPanelVisible;
        set => SetProperty(ref _isLinksPanelVisible, value);
    }

    // ── Attachments ─────────────────────────────────────────────────────────────

    public IReadOnlyList<AttachmentItem> Attachments
    {
        get => _attachments;
        private set
        {
            if (SetProperty(ref _attachments, value))
                OnPropertyChanged(nameof(HasAttachments));
        }
    }

    public bool HasAttachments => Attachments.Count > 0;

    // ── Recent files ────────────────────────────────────────────────────────────

    public IReadOnlyList<RecentItem> RecentFiles
    {
        get => _recentFiles;
        private set
        {
            if (SetProperty(ref _recentFiles, value))
                OnPropertyChanged(nameof(HasRecent));
        }
    }

    public bool HasRecent => RecentFiles.Count > 0;

    // ── Status ──────────────────────────────────────────────────────────────────

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
                OnPropertyChanged(nameof(HasStatus));
        }
    }

    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);

    public bool IsStatusError
    {
        get => _isStatusError;
        private set => SetProperty(ref _isStatusError, value);
    }

    // ── Actions ─────────────────────────────────────────────────────────────────

    public async Task PickAndOpenAsync()
    {
        try
        {
            var path = await _dialogs.PickEmlFileAsync(GetStartFolder());
            if (path is not null)
                await OpenFileAsync(path);
        }
        catch (Exception ex)
        {
            ShowStatus($"Couldn't show the Open dialog: {ex.Message}", isError: true);
        }
    }

    /// <summary>Opens a file from the dialog, a drop or the Recent list. Only valid EML files reach the history.</summary>
    public async Task OpenFileAsync(string path)
    {
        var name = Path.GetFileName(path);
        if (IsLoading)
        {
            ShowStatus($"Still opening the previous file – try “{name}” again in a moment.");
            return;
        }

        if (!File.Exists(path))
        {
            ShowStatus($"“{name}” no longer exists.", isError: true);
            _state.Remove(path);
            RefreshRecent();
            return;
        }

        IsLoading = true;
        try
        {
            var document = await Task.Run(() => EmlDocument.LoadAsync(path));
            var mode = _state.PreferredView == BodyViewMode.Html && !document.HasHtml ? BodyViewMode.Text : _state.PreferredView;
            var view = await Task.Run(() => ViewRenderer.Render(document, mode));

            _renderCache.Clear();
            _renderCache[view.Mode] = view;

            Document = document;
            Attachments = document.Attachments.Select(a => new AttachmentItem(a)).ToList();
            ApplyView(view);

            // Copies of dropped messages live in the app's own folder; don't make that the Open dialog's start folder.
            _state.RecordOpened(document.FilePath, document.Subject, document.From, updateLastFolder: !AppPaths.IsInternal(document.FilePath));
            RefreshRecent();
            ClearStatus();
        }
        catch (InvalidEmlException ex)
        {
            ShowStatus($"“{name}” isn't a valid EML file. {ex.Message}", isError: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowStatus($"Couldn't read “{name}”: {ex.Message}", isError: true);
        }
        catch (Exception ex)
        {
            // Anything else (a malformed part MimeKit chokes on, a rendering bug, …) must not take the app down:
            // this is called from async-void UI handlers.
            ShowStatus($"Couldn't display “{name}”: {ex.Message}", isError: true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public Task OpenRecentAsync(RecentItem item) => OpenFileAsync(item.Path);

    public void RemoveRecent(RecentItem item)
    {
        _state.Remove(item.Path);
        RefreshRecent();
    }

    void ClearRecent()
    {
        _state.ClearRecent();
        RefreshRecent();
    }

    public async Task SetViewModeAsync(BodyViewMode mode)
    {
        var document = Document;
        if (document is null || IsLoading || (mode == BodyViewMode.Html && !document.HasHtml))
            return;

        _state.PreferredView = mode;
        if (!_renderCache.TryGetValue(mode, out var view))
        {
            try
            {
                view = await Task.Run(() => ViewRenderer.Render(document, mode));
            }
            catch (Exception ex)
            {
                ShowStatus($"Couldn't show the {mode} view: {ex.Message}", isError: true);
                return;
            }

            if (!ReferenceEquals(document, Document))
                return; // another file was opened meanwhile
            _renderCache[mode] = view;

            if (_state.PreferredView != mode)
                return; // the user picked another view while this one was rendering
        }

        ApplyView(view);
    }

    public async Task CopyAsync(string text, string what = "Link")
    {
        try
        {
            await Clipboard.Default.SetTextAsync(text);
            ShowStatus($"{what} copied to the clipboard");
        }
        catch (Exception ex)
        {
            ShowStatus($"Couldn't copy: {ex.Message}", isError: true);
        }
    }

    async Task CopyAllLinksAsync()
    {
        if (Links.Count > 0)
            await CopyAsync(string.Join(Environment.NewLine, Links.Select(l => l.Url)), Links.Count == 1 ? "1 link" : $"{Links.Count} links");
    }

    /// <summary>Opens a link in the default browser (or mail app for mailto:).</summary>
    public async Task LaunchAsync(string url)
    {
        // A double-click, or a click that both the WebView and the page script report, shouldn't open two tabs.
        var now = DateTime.UtcNow;
        if (_lastLaunch.Url == url && now - _lastLaunch.At < TimeSpan.FromSeconds(1))
            return;
        _lastLaunch = (url, now);

        try
        {
            if (!await Launcher.Default.OpenAsync(new Uri(url)))
                ShowStatus($"No app is available to open {url}", isError: true);
        }
        catch (Exception ex)
        {
            ShowStatus($"Couldn't open the link: {ex.Message}", isError: true);
        }
    }

    public async Task SaveAttachmentAsync(AttachmentItem item)
    {
        try
        {
            var folder = Document is null ? null : Path.GetDirectoryName(Document.FilePath);
            var saved = await _dialogs.SaveFileAsync(FileNames.Sanitize(item.FileName), item.Attachment.Content, folder);
            if (saved is not null)
                ShowStatus($"Saved {Path.GetFileName(saved)}");
        }
        catch (Exception ex)
        {
            ShowStatus($"Couldn't save “{item.FileName}”: {ex.Message}", isError: true);
        }
    }

    public void ShowStatus(string message, bool isError = false)
    {
        _statusCts?.Cancel();
        var cts = _statusCts = new CancellationTokenSource();

        StatusMessage = message;
        IsStatusError = isError;

        _ = ClearLaterAsync(isError ? TimeSpan.FromSeconds(8) : TimeSpan.FromSeconds(3), cts.Token);
    }

    async Task ClearLaterAsync(TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token);
            if (!token.IsCancellationRequested)
                ClearStatus();
        }
        catch (TaskCanceledException)
        {
            // superseded by a newer message
        }
    }

    void ClearStatus()
    {
        _statusCts?.Cancel();
        StatusMessage = null;
        IsStatusError = false;
    }

    string? GetStartFolder()
    {
        var folder = _state.LastFolder;
        if (folder is not null && Directory.Exists(folder))
            return folder;
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Directory.Exists(documents) ? documents : null;
    }

    void ApplyView(RenderedView view)
    {
        CurrentView = view;
        Links = view.Links.Select(l => new LinkItem(l)).ToList();
    }

    void RefreshRecent()
    {
        var current = Document?.FilePath;
        RecentFiles = _state.Recent
            .Select((r, i) => new RecentItem(r, i + 1, File.Exists(r.Path), current is not null && string.Equals(r.Path, current, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }
}
