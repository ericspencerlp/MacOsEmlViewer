using System.Text.Json;
using System.Text.Json.Serialization;
using MyEmlViewer.Core.Rendering;

namespace MyEmlViewer.Core.History;

/// <summary>An entry in the recently-opened list.</summary>
public sealed record RecentFile(string Path, string? Subject, string? From, DateTimeOffset LastOpened)
{
    [JsonIgnore]
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Persists the recent-files history, the folder the last file was opened from and the preferred
/// body view, as a small JSON file in the app's data directory.
/// </summary>
public sealed class AppStateStore
{
    public const int DefaultMaxRecent = 20;

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // Windows and (default) macOS file systems are case-insensitive.
    static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    readonly string _filePath;
    readonly int _maxRecent;
    readonly Lock _lock = new();
    State _state;

    public AppStateStore(string filePath, int maxRecent = DefaultMaxRecent)
    {
        _filePath = filePath;
        _maxRecent = maxRecent;
        _state = Load(filePath);
    }

    public IReadOnlyList<RecentFile> Recent
    {
        get { lock (_lock) return _state.Recent.ToList(); }
    }

    /// <summary>The folder of the most recently opened file; used as the starting folder for the Open dialog.</summary>
    public string? LastFolder
    {
        get { lock (_lock) return _state.LastFolder; }
    }

    public BodyViewMode PreferredView
    {
        get { lock (_lock) return _state.PreferredView; }
        set
        {
            lock (_lock)
            {
                if (_state.PreferredView == value) return;
                _state.PreferredView = value;
                Save();
            }
        }
    }

    /// <summary>
    /// Records a successfully opened file and (optionally) remembers its folder. A new file goes to the top of the
    /// history; a file already in it is refreshed where it is, so reopening doesn't reorder the list.
    /// </summary>
    /// <param name="updateLastFolder">False for files that live in an app-internal folder (e.g. copies of dropped messages).</param>
    public void RecordOpened(string path, string? subject, string? from, bool updateLastFolder = true)
    {
        var fullPath = System.IO.Path.GetFullPath(path);
        lock (_lock)
        {
            var entry = new RecentFile(fullPath, NullIfEmpty(subject), NullIfEmpty(from), DateTimeOffset.Now);
            var index = _state.Recent.FindIndex(r => PathComparer.Equals(r.Path, fullPath));
            if (index >= 0)
            {
                _state.Recent[index] = entry;
            }
            else
            {
                _state.Recent.Insert(0, entry);
                if (_state.Recent.Count > _maxRecent)
                    _state.Recent.RemoveRange(_maxRecent, _state.Recent.Count - _maxRecent);
            }

            if (updateLastFolder)
                _state.LastFolder = System.IO.Path.GetDirectoryName(fullPath);
            Save();
        }
    }

    public void Remove(string path)
    {
        lock (_lock)
        {
            if (_state.Recent.RemoveAll(r => PathComparer.Equals(r.Path, path)) > 0)
                Save();
        }
    }

    public void ClearRecent()
    {
        lock (_lock)
        {
            _state.Recent.Clear();
            Save();
        }
    }

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    static State Load(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                var state = JsonSerializer.Deserialize<State>(File.ReadAllText(filePath), JsonOptions);
                if (state is not null)
                {
                    state.Recent = state.Recent.Where(r => !string.IsNullOrWhiteSpace(r.Path)).ToList();
                    return state;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A corrupt or unreadable state file just means starting with an empty history.
        }

        return new State();
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_filePath)!);
            var temp = _filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_state, JsonOptions));
            File.Move(temp, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // History is a convenience; never fail the user's action because it couldn't be saved.
        }
    }

    sealed class State
    {
        public List<RecentFile> Recent { get; set; } = [];
        public string? LastFolder { get; set; }
        public BodyViewMode PreferredView { get; set; } = BodyViewMode.Html;
    }
}
