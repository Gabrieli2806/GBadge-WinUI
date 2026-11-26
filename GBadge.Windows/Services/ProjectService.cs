namespace GBadge.Windows.Services;

/// <summary>
/// The design being edited. Every change is kept in
/// %LOCALAPPDATA%\GBadge\current.gbadge (written a moment after the last edit),
/// so closing the app never loses work; Save writes a .gbadge file the user chose.
/// </summary>
public sealed class ProjectService
{
    public static ProjectService Instance { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _autosavePath;
    private Timer? _autosave;

    private ProjectService()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GBadge");
        Directory.CreateDirectory(folder);
        _autosavePath = Path.Combine(folder, "current.gbadge");
        Current = TryRead(_autosavePath) ?? BadgeProject.CreateDefault();
        FilePath = SettingsService.Instance.Settings.LastFilePath;
    }

    public BadgeProject Current { get; private set; }

    /// <summary>The file the design was opened from or saved to; null for a new one.</summary>
    public string? FilePath { get; private set; }

    /// <summary>Changed since it was last opened or saved to its file.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Raised when a different design is loaded (New, Open), not on every edit.</summary>
    public event Action? ProjectReplaced;

    public string DisplayName => FilePath is null ? Loc.Get("UntitledDesign") : Path.GetFileNameWithoutExtension(FilePath);

    /// <summary>Call after any edit to <see cref="Current"/>.</summary>
    public void MarkChanged()
    {
        IsDirty = true;
        _autosave?.Dispose();
        // The design is serialised on the UI thread, where it is edited; only the file write leaves it.
        _autosave = new Timer(_ => UiThread.Post(() =>
        {
            var json = Serialize(Current);
            _ = Task.Run(() => WriteText(_autosavePath, json));
        }), null, 600, Timeout.Infinite);
    }

    /// <summary>Starts a new, unsaved design: the default one or the given example.</summary>
    public void New(BadgeProject? project = null)
    {
        Replace(project ?? BadgeProject.CreateDefault(), null);
    }

    public bool Open(string path)
    {
        var project = TryRead(path);
        if (project is null) return false;
        Replace(project, path);
        return true;
    }

    public bool SaveTo(string path)
    {
        try
        {
            Write(path, Current);
            FilePath = path;
            IsDirty = false;
            SettingsService.Instance.Settings.LastFilePath = path;
            SettingsService.Instance.Save();
            return true;
        }
        catch (Exception ex)
        {
            App.Log($"Save failed: {ex.Message}");
            return false;
        }
    }

    public void Flush()
    {
        _autosave?.Dispose();
        WriteAutosave();
    }

    private void Replace(BadgeProject project, string? path)
    {
        Current = project;
        FilePath = path;
        IsDirty = false;
        SettingsService.Instance.Settings.LastFilePath = path;
        SettingsService.Instance.Save();
        WriteAutosave();
        ProjectReplaced?.Invoke();
    }

    private void WriteAutosave() => WriteText(_autosavePath, Serialize(Current));

    private static string Serialize(BadgeProject project) => JsonSerializer.Serialize(project, JsonOptions);

    private static readonly object FileGate = new();

    private static void WriteText(string path, string json)
    {
        lock (FileGate)
        {
            try
            {
                var temp = path + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex)
            {
                App.Log($"Write failed for {path}: {ex.Message}");
            }
        }
    }

    private static void Write(string path, BadgeProject project)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, Serialize(project));
        File.Move(temp, path, overwrite: true);
    }

    private static BadgeProject? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var project = JsonSerializer.Deserialize<BadgeProject>(File.ReadAllText(path), JsonOptions);
            project?.Normalize();
            return project;
        }
        catch (Exception ex)
        {
            App.Log($"Could not read {path}: {ex.Message}");
            return null;
        }
    }
}
