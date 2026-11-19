using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

/// <summary>Saves the live match to matchstate.json every 2 seconds (if it changed) and when the app closes.</summary>
public partial class AutoSaveService : ObservableObject
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly MatchStateService _match;
    private readonly string _path;
    private string BackupPath => _path + ".bak";
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private string? _lastSaved;
    private DateTime? _lastSavedAt;
    private bool _primaryUnreadable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private string? _saveError;

    public string StatusText => SaveError != null ? "Match save failed · retrying"
        : _lastSavedAt is DateTime at ? $"Match saved {at:T}" : "Match autosave ready";

    public bool LoadedBackup { get; private set; }
    public string? LoadWarning { get; private set; }

    public AutoSaveService(MatchStateService match) : this(match, AppPaths.MatchStateFile) { }

    internal AutoSaveService(MatchStateService match, string path)
    {
        _match = match;
        _path = path;
        _timer.Tick += (_, _) => SaveNow();
    }

    /// <summary>Reads the saved match. Returns null if there is none or it can't be read.</summary>
    public MatchState? Load()
    {
        LoadedBackup = false;
        LoadWarning = null;
        _primaryUnreadable = false;
        _lastSaved = null;
        foreach (var path in new[] { _path, BackupPath })
        {
            try
            {
                var json = File.ReadAllText(path);
                var state = JsonSerializer.Deserialize<MatchState>(json)
                    ?? throw new JsonException("Empty match data.");
                state.Normalize();
                LoadedBackup = path == BackupPath;
                if (!LoadedBackup)
                {
                    _lastSaved = json;
                    _lastSavedAt = File.GetLastWriteTime(path);
                }
                return state;
            }
            catch (FileNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                if (path == _path) _primaryUnreadable = true;
                LoadWarning = $"Could not read {Path.GetFileName(path)}. {ex.Message}";
            }
        }
        return null;
    }

    public void Start() => _timer.Start();

    public void SaveNow()
    {
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(_match.State, JsonOptions);
            if (json == _lastSaved && SaveError == null) return;

            File.WriteAllText(temp, json);
            if (File.Exists(_path))
                File.Replace(temp, _path, _primaryUnreadable ? _path + ".damaged" : BackupPath);
            else
                File.Move(temp, _path);

            _primaryUnreadable = false;
            _lastSaved = json;
            _lastSavedAt = DateTime.Now;
            SaveError = null;
            OnPropertyChanged(nameof(StatusText));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            SaveError = ex.Message;
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
