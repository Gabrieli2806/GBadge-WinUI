using System.Text;
using G2806.Common.Storage;

namespace GBadge.Windows.Services;

public enum OpenResult
{
    Opened,

    /// <summary>The user kept the current design.</summary>
    Cancelled,

    /// <summary>The file is missing, damaged or not a design; nothing changed.</summary>
    Unreadable,

    /// <summary>A later version of the app wrote the file; nothing changed.</summary>
    Newer,
}

public enum SaveResult
{
    Saved,
    Failed,

    /// <summary>The file there was written by a later version of the app and was left as it is.</summary>
    Newer,
}

/// <summary>
/// The design being edited, its file and its autosave, without any UI: <see cref="ProjectService"/> gives it the
/// app's folder, settings and log. It is built into the tests, so it names no type of WinUI or of the app.
/// Everything but the action <see cref="PrepareAutosave"/> returns runs on the UI thread.
/// </summary>
public sealed class DesignDocument
{
    private readonly object _fileGate = new();
    private readonly GuardedFile _autosave;
    private readonly Action<string> _log;
    private readonly Action<string?> _rememberFile;
    private string? _rememberedFile;

    // The number of the last change, and of the last one that is on the disk.
    private int _version;
    private int _written;
    private bool _autosaved = true;
    private bool _discarded;

    // Where the design goes when the autosave cannot take it. One file per run: an earlier one may still wait.
    private readonly string _rescuePath;
    private readonly bool _isExample;

    /// <param name="autosave">Where the current design is kept between runs; not loaded yet.</param>
    /// <param name="lastFilePath">The file the autosaved design came from, as remembered by <paramref name="rememberFile"/>.</param>
    /// <param name="fallback">The design to show when there is no autosave to load.</param>
    /// <param name="log">Where failures are written.</param>
    /// <param name="rememberFile">Stores the design's file for the next run.</param>
    public DesignDocument(GuardedFile autosave, string? lastFilePath, Func<BadgeProject> fallback,
        Action<string> log, Action<string?> rememberFile)
    {
        _autosave = autosave;
        _log = log;
        _rememberFile = rememberFile;
        _rememberedFile = lastFilePath;
        var folder = Path.GetDirectoryName(autosave.Path)!;
        _rescuePath = Path.Combine(folder, $"unsaved.{DateTime.UtcNow:yyyyMMddHHmmssfff}.gbadge");
        if (Directory.Exists(folder)) Rescued = [.. Directory.GetFiles(folder, "unsaved.*.gbadge").Order(StringComparer.Ordinal)];

        // A design from a later version is not damage: GuardedFile would put an older copy in its place.
        var loaded = autosave.Load(content =>
        {
            try
            {
                return BadgeProject.FromJson(Encoding.UTF8.GetString(content).TrimStart('\uFEFF'));
            }
            catch (NewerDesignException)
            {
                AutosaveIsNewer = true;
                return new BadgeProject();
            }
        });
        if (AutosaveIsNewer) loaded = null;
        Current = loaded ?? fallback();
        _isExample = loaded is null;

        // The file belongs to the design in the autosave. Without it, the fallback design would carry that
        // file's name and Save would write over the user's work.
        if (loaded is null) return;
        FilePath = lastFilePath;

        // Edits are autosaved, not written to the file, so after a restart the two can differ.
        IsDirty = FilePath is not null && Read(FilePath).Project?.ToJson() != Current.ToJson();
    }

    public BadgeProject Current { get; private set; }

    /// <summary>The file the design was opened from or saved to; null for a new one.</summary>
    public string? FilePath { get; private set; }

    /// <summary>Differs from its file.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>
    /// The autosave was written by a later version of the app, so <see cref="Current"/> is the fallback design.
    /// It is left as it is for that version, and nothing is autosaved in this run.
    /// </summary>
    public bool AutosaveIsNewer { get; private set; }

    private bool CanAutosave => !AutosaveIsNewer && _autosave.CanSave;

    /// <summary>Designs of earlier runs that the autosave could not take, oldest first.</summary>
    public string[] Rescued { get; } = [];

    /// <summary>
    /// Closing now would leave changes that the next start does not open by itself: ask first. Call
    /// <see cref="Flush"/> before.
    /// </summary>
    public bool AskBeforeClosing
    {
        get { lock (_fileGate) return !_autosaved && !_discarded && NeedsConfirmation; }
    }

    /// <summary>Replacing the design would lose work that is in no file the user chose.</summary>
    public bool NeedsConfirmation => !(_isExample && _version == 0) && Current.Messages.Any(m => m.HasContent) && (FilePath is null || IsDirty);

    /// <summary>Raised when a different design is loaded, not on every edit.</summary>
    public event Action? Replaced;

    /// <summary>Call after any edit to <see cref="Current"/>.</summary>
    public void MarkChanged()
    {
        IsDirty = true;
        _version++;
    }

    /// <summary>Puts another design in place without asking.</summary>
    public void Replace(BadgeProject project, string? path)
    {
        Current = project;
        FilePath = path;
        IsDirty = false;
        _version++;
        // Remembered only once its design is in the autosave: the other way round, a failed write would leave the
        // old design under the new file's name. After a failure the next start has no name rather than a wrong one.
        Remember(PrepareAutosave()() ? path : null);
        Replaced?.Invoke();
    }

    /// <summary>Opens a file without asking.</summary>
    public OpenResult Open(string path)
    {
        var (project, result) = Read(path);
        if (project is not null) Replace(project, path);
        return result;
    }

    /// <summary>Opens a file, asking <paramref name="confirm"/> first when that would lose work.</summary>
    public async Task<OpenResult> OpenAsync(string path, Func<Task<bool>> confirm)
    {
        // Read before asking (no question for a damaged file) and again after it: the answer can be to save the
        // current design, and that may be this same file.
        if (Read(path) is { Project: null, Result: var refused }) return refused;
        if (NeedsConfirmation && !await confirm()) return OpenResult.Cancelled;
        return Open(path);
    }

    public SaveResult SaveTo(string path)
    {
        if (File.Exists(path) && Read(path).Result == OpenResult.Newer) return SaveResult.Newer;
        try
        {
            AtomicFile.WriteAllText(path, Current.ToJson());
        }
        catch (Exception ex)
        {
            _log($"The design could not be saved: {ex.GetType().Name}");
            return SaveResult.Failed;
        }
        FilePath = path;
        IsDirty = false;
        _version++;                       // a write prepared before this must not bring the rescue file back
        PrepareAutosave()();
        Remember(path);
        return SaveResult.Saved;
    }

    /// <summary>Opens one of <see cref="Rescued"/> as an unsaved design. Its file goes once the design is kept elsewhere.</summary>
    public OpenResult OpenRescued(string path)
    {
        var (project, result) = Read(path);
        if (project is null) return result;
        Replace(project, null);
        bool kept;
        lock (_fileGate) kept = _written == _version;
        if (kept) Delete(path);
        return result;
    }

    public void DeleteRescued(string path) => Delete(path);

    /// <summary>The user is closing and does not want the changes: nothing is written any more.</summary>
    public void Discard()
    {
        lock (_fileGate)
        {
            _discarded = true;
            Delete(_rescuePath);
        }
    }

    /// <summary>
    /// Takes the design as it is now and returns the write of its autosave, which may run on any thread. A
    /// write that comes after a newer one does nothing. It returns whether the autosave is up to date; when it
    /// cannot be, work that is in no file goes to a file of its own, which the next start offers.
    /// </summary>
    public Func<bool> PrepareAutosave()
    {
        if (FilePath is null) Remember(null);
        int version = _version;
        bool needed = NeedsConfirmation;
        var json = Current.ToJson();
        return () =>
        {
            lock (_fileGate)
            {
                if (_discarded || version < _written) return _autosaved;
                _autosaved = CanAutosave && _autosave.Save(json);
                if (_autosaved || !needed) Delete(_rescuePath);
                if (_autosaved || !needed || Rescue(json)) _written = version;
                return _autosaved;
            }
        };
    }

    /// <summary>Writes the autosave if something changed since the last write; an untouched one is left alone.</summary>
    public void Flush()
    {
        lock (_fileGate)
        {
            if (_written == _version && (_autosaved || !CanAutosave)) return;
        }
        PrepareAutosave()();
    }

    private void Remember(string? path)
    {
        // It goes with the design in the autosave, and that one stays as it is.
        if (!CanAutosave || _rememberedFile == path) return;
        _rememberedFile = path;
        _rememberFile(path);
    }

    private bool Rescue(string json)
    {
        try
        {
            AtomicFile.WriteAllText(_rescuePath, json);
            return true;
        }
        catch (Exception ex)
        {
            _log($"The design could not be kept in a file of its own: {ex.GetType().Name}");
            return false;
        }
    }

    private void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            _log($"A rescued design could not be deleted: {ex.GetType().Name}");
        }
    }

    /// <summary>Reads a file of the user's. The log gets no name and no content.</summary>
    private (BadgeProject? Project, OpenResult Result) Read(string path)
    {
        try
        {
            if (BadgeProject.FromJson(File.ReadAllText(path)) is { } project) return (project, OpenResult.Opened);
        }
        catch (NewerDesignException ex)
        {
            _log($"A design file was not read: {ex.Message}");
            return (null, OpenResult.Newer);
        }
        catch (Exception ex)
        {
            _log($"A design file could not be read: {ex.GetType().Name}");
        }
        return (null, OpenResult.Unreadable);
    }
}
