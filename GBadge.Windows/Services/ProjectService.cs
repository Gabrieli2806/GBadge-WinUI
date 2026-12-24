using G2806.Common.Storage;

namespace GBadge.Windows.Services;

/// <summary>
/// The app's <see cref="DesignDocument"/>. Every change is kept in
/// %LOCALAPPDATA%\GBadge\current.gbadge (written a moment after the last edit, with a copy next to it),
/// so closing the app never loses work; Save writes a .gbadge file the user chose.
/// </summary>
public sealed class ProjectService
{
    public static ProjectService Instance { get; } = new();

    private readonly DesignDocument _document;
    private Timer? _autosave;
    private string? _openRequest;
    private bool _newerShown;
    private bool _rescuedTaken;

    private ProjectService()
    {
        _document = new DesignDocument(
            new GuardedFile(Path.Combine(AppInfo.DataFolder, "current.gbadge"), Loc.Get("AutosaveName")),
            SettingsService.Instance.Settings.LastFilePath,
            () => BadgeProject.CreateDefault(Loc.Get("ExampleHelloText")),
            AppLog.Write,
            path =>
            {
                SettingsService.Instance.Settings.LastFilePath = path;
                SettingsService.Instance.Save();
            });
    }

    public BadgeProject Current => _document.Current;

    /// <inheritdoc cref="DesignDocument.FilePath"/>
    public string? FilePath => _document.FilePath;

    /// <inheritdoc cref="DesignDocument.IsDirty"/>
    public bool IsDirty => _document.IsDirty;

    /// <inheritdoc cref="DesignDocument.NeedsConfirmation"/>
    public bool NeedsConfirmation => _document.NeedsConfirmation;

    /// <summary>Raised when a different design is loaded (New, Open), not on every edit.</summary>
    public event Action? ProjectReplaced
    {
        add => _document.Replaced += value;
        remove => _document.Replaced -= value;
    }

    /// <summary>A file waits to be opened: see <see cref="TakeOpenRequest"/>.</summary>
    public event Action? OpenRequested;

    public string DisplayName => FilePath is null ? Loc.Get("UntitledDesign") : Path.GetFileNameWithoutExtension(FilePath);

    /// <summary>Call after any edit to <see cref="Current"/>.</summary>
    public void MarkChanged()
    {
        _document.MarkChanged();
        _autosave?.Dispose();
        // The design is serialised on the UI thread, where it is edited; only the file write leaves it.
        _autosave = new Timer(_ => UiThread.Post(() =>
        {
            var write = _document.PrepareAutosave();
            _ = Task.Run(write);
        }), null, 600, Timeout.Infinite);
    }

    /// <summary>Starts a new, unsaved design: the default one or the given example.</summary>
    public void New(BadgeProject? project = null) =>
        _document.Replace(project ?? BadgeProject.CreateDefault(Loc.Get("ExampleHelloText")), null);

    /// <summary>Opens a file without asking; the caller already did.</summary>
    public OpenResult Open(string path) => _document.Open(path);

    /// <inheritdoc cref="DesignDocument.OpenAsync"/>
    public Task<OpenResult> OpenAsync(string path, Func<Task<bool>> confirm) => _document.OpenAsync(path, confirm);

    /// <summary>
    /// Windows asked for a file (a double click). The Messages page opens it, now or as soon as it is on
    /// screen, because only a page can ask about the design that would be replaced.
    /// </summary>
    public void RequestOpen(string path)
    {
        _openRequest = path;
        OpenRequested?.Invoke();
    }

    /// <summary>The file that waits to be opened, once; null when there is none.</summary>
    public string? TakeOpenRequest()
    {
        var path = _openRequest;
        _openRequest = null;
        return path;
    }

    /// <summary>
    /// True once, when a later version of the app wrote the design of the last run. The library's StorageNotice
    /// tells about a damaged one.
    /// </summary>
    public bool TakeNewerNotice()
    {
        if (!_document.AutosaveIsNewer || _newerShown) return false;
        _newerShown = true;
        return true;
    }

    /// <summary>The <see cref="DesignDocument.Rescued"/> designs to offer, once per run.</summary>
    public string[] TakeRescued()
    {
        if (_rescuedTaken) return [];
        _rescuedTaken = true;
        return _document.Rescued;
    }

    /// <inheritdoc cref="DesignDocument.OpenRescued"/>
    public OpenResult OpenRescued(string path) => _document.OpenRescued(path);

    public void DeleteRescued(string path) => _document.DeleteRescued(path);

    /// <inheritdoc cref="DesignDocument.AskBeforeClosing"/>
    public bool AskBeforeClosing => _document.AskBeforeClosing;

    /// <inheritdoc cref="DesignDocument.Discard"/>
    public void Discard() => _document.Discard();

    public SaveResult SaveTo(string path) => _document.SaveTo(path);

    public void Flush()
    {
        _autosave?.Dispose();
        _document.Flush();
    }
}
