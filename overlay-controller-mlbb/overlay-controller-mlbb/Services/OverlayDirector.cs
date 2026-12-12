using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

/// <summary>
/// Decides what is shown in the overlay page and when it disappears:
/// the base layer (one persistent overlay), the event queue, panic, undo and restore.
/// </summary>
public class OverlayDirector : ObservableObject
{
    private sealed record BaseEntry(string Key, Dictionary<string, string>? Extra, bool Dummy, bool Undoable);
    private sealed record QueuedEvent(string Id, string Key, Dictionary<string, string>? Extra, bool Dummy, int DurationMs);

    private sealed record StageEntry(string Key, Func<Dictionary<string, string>?> Extra);
    private StageEntry? _staged;
    private sealed record LiveOutput(ShowMessage? Base, BaseEntry? Entry, BaseEntry? Restore, BaseEntry[] History, StageEntry? Staged, bool StartedFromSetup);
    private LiveOutput? _live;
    public bool IsRehearsal => _match.IsRehearsal;
    public bool RehearsalStartedFromSetup => _live?.StartedFromSetup == true;
    public ShowMessage? CurrentGraphic { get { lock (_gate) return _currentEvent ?? _base; } }
    public string? StagedKey => _staged?.Key;
    public ShowMessage? StagedGraphic
    {
        get
        {
            if (_staged is not { } entry) return null;
            var data = PlaceholderBuilder.Build(_match.State, false, entry.Extra());
            foreach (var (key, value) in _stats.Snapshot(IsRehearsal).Data) data[key] = value;
            return new() { Key = entry.Key, Layer = OverlayLayers.Base,
                Data = data };
        }
    }

    public void Stage(string key, Func<Dictionary<string, string>?>? extra = null)
    {
        _staged = new(key, extra ?? (() => null));
        OutputChanged();
    }

    public void ClearStage()
    {
        _staged = null;
        OutputChanged();
    }

    public async Task TakeAsync()
    {
        if (_staged is not { } entry) return;
        if (!_server.IsRunning) throw new InvalidOperationException("The overlay server is offline. Open Connections.");
        if (!IsRehearsal && !BroadcastChecks.HasGraphic(entry.Key, _server.DesignProvider?.Invoke(entry.Key)))
            throw new InvalidOperationException($"The graphic {entry.Key} has no saved artwork. Import its overlay pack before taking it live.");
        await ShowBaseAsync(entry.Key, entry.Extra(), undoable: true);
        if (ReferenceEquals(entry, _staged)) ClearStage();
    }

    public void StartRehearsal(bool startedFromSetup = false)
    {
        lock (_gate)
        {
            if (_live != null) return;
            if (_pumping) throw new InvalidOperationException("Wait for the live event queue to finish before rehearsing.");
            _live = new(_base, _baseEntry, _restoreEntry, _history.ToArray(), _staged, startedFromSetup);
            _match.StartRehearsal();
            _base = null;
            _baseEntry = _restoreEntry = null;
            _staged = null;
            _history.Clear();
        }
        OutputChanged();
    }

    public async Task EndRehearsalAsync()
    {
        if (_live is not { } live) return;
        try
        {
            await HideAllAsync();
            if (_pumpTask != null) await _pumpTask;
        }
        finally
        {
            lock (_gate)
            {
                _match.EndRehearsal();
                _base = live.Base;
                _baseEntry = live.Entry;
                _restoreEntry = live.Restore;
                _history.Clear();
                _history.AddRange(live.History);
                _staged = live.Staged;
                _live = null;
            }
            OutputChanged();
        }
    }

    private Task SendAsync(string method, object? payload = null) =>
        _server.SendAsync(method, payload, IsRehearsal);

    private const int GapMs = 450;   // lets the fade-out finish before the next overlay appears

    private readonly WebServerHost _server;
    private readonly MatchStateService _match;
    private readonly SettingsService _settings;
    private readonly LiveStatService _stats;
    private readonly object _gate = new();

    // Base layer
    private ShowMessage? _base;                              // what the overlay page shows now
    private BaseEntry? _baseEntry;                           // how to rebuild it
    private readonly List<BaseEntry> _history = new();       // base overlays shown by buttons (for "cancel last")
    private BaseEntry? _restoreEntry;                        // what the panic button hid

    // Event layer
    private readonly List<QueuedEvent> _queue = new();       // waiting
    private ShowMessage? _currentEvent;                      // on screen now
    private CancellationTokenSource? _skipCurrent;           // cuts the current one short
    private bool _pumping;
    private Task? _pumpTask;                                   // is the queue loop running?

    public OverlayDirector(WebServerHost server, MatchStateService match, SettingsService settings, LiveStatService stats)
    {
        _server = server;
        _match = match;
        _settings = settings;
        _stats = stats;
    }

    public record OutputState(string? Base, string? Event, int Waiting, bool CanCancel, bool CanRestore);
    public OutputState Output
    {
        get
        {
            lock (_gate) return new(_base?.Key, _currentEvent?.Key, _queue.Count,
                _queue.Count > 0 || _currentEvent != null || (_base != null && _history.Count > 0 && _history[^1].Undoable), _restoreEntry != null);
        }
    }

    private void OutputChanged() => OnPropertyChanged(nameof(Output));

    private static string NewId() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>What an overlay page should show right after it connects.</summary>
    public SnapshotMessage GetSnapshot() => GetSnapshot(IsRehearsal);

    public SnapshotMessage GetSnapshot(bool rehearsal)
    {
        lock (_gate)
            return new SnapshotMessage
            {
                Base = rehearsal ? (_live != null ? _base : null) : (_live == null ? _base : _live.Base),
                LiveStats = _stats.Snapshot(rehearsal)
            };
    }

    /// <summary>Simple entry point used by the test buttons.</summary>
    public Task ShowAsync(string key, string layer, int durationMs = 0, bool dummyData = false,
                          Dictionary<string, string>? extra = null) =>
        layer == OverlayLayers.Base
            ? ShowBaseAsync(key, extra, false, dummyData)
            : ShowEventAsync(key, extra, dummyData, durationMs > 0 ? durationMs : null);

    // ================= Base layer =================

    /// <summary>Shows a persistent overlay (replaces the previous one). undoable = "Cancel last" can go back to it.</summary>
    public async Task ShowBaseAsync(string key, Dictionary<string, string>? extra = null,
                                    bool undoable = false, bool dummy = false)
    {
        var entry = new BaseEntry(key, extra, dummy, undoable);
        lock (_gate)
        {
            if (undoable && _baseEntry != null && _history.Count == 0) _history.Add(_baseEntry);
            if (undoable) _history.Add(entry);
            else _history.Clear();      // a state overlay starts a new chain
            _restoreEntry = null;
        }
        await ShowBaseCoreAsync(entry);
    }

    private async Task ShowBaseCoreAsync(BaseEntry entry)
    {
        var message = new ShowMessage
        {
            Id = NewId(),
            Key = entry.Key,
            Layer = OverlayLayers.Base,
            DurationMs = 0,
            Data = PlaceholderBuilder.Build(_match.State, entry.Dummy, entry.Extra),
            LiveStats = _stats.Snapshot(IsRehearsal)
        };

        lock (_gate)
        {
            _base = message;
            _baseEntry = entry;
        }
        var label = OverlayCatalog.All.FirstOrDefault(info => info.Key == entry.Key)?.Label.Replace(" (stays)", "") ?? entry.Key;
        _match.Record($"Shown · {label}");
        OutputChanged();
        await SendAsync("Show", message);
    }

    private async Task HideBaseAsync()
    {
        string? id;
        lock (_gate)
        {
            id = _base?.Id;
            _base = null;
            _baseEntry = null;
        }
        OutputChanged();
        if (id != null) await SendAsync("Hide", id);
    }

    /// <summary>Refreshes the placeholders of what is on screen (after picks, bans, names... change).</summary>
    public async Task UpdateDataAsync()
    {
        Dictionary<string, string>? data = null;
        lock (_gate)
        {
            if (_base != null && _baseEntry != null)
            {
                data = PlaceholderBuilder.Build(_match.State, _baseEntry.Dummy, _baseEntry.Extra);
                _base.Data = data;
            }
        }

        OutputChanged();
        if (data == null) return;
        try { await SendAsync("Update", data); }
        catch { /* the overlay page will catch up on its next snapshot */ }
    }

    // ================= Event layer (queue) =================

    /// <summary>Queues a short overlay. Whether it waits or replaces depends on the queue mode in Settings.</summary>
    public Task<string> ShowEventAsync(string key, Dictionary<string, string>? extra = null,
                                       bool dummy = false, int? durationMs = null, string? replaceId = null)
    {
        var settings = _settings.Current;
        var duration = durationMs ?? DesignDurationMs(key) ?? Math.Clamp(settings.EventDurationMs, 300, 30000);
        var item = new QueuedEvent(NewId(), key, extra, dummy, duration);

        var startLoop = false;

        lock (_gate)
        {
            var queuedIndex = replaceId == null ? -1 : _queue.FindIndex(entry => entry.Id == replaceId);
            if (queuedIndex >= 0)
            {
                _queue[queuedIndex] = item;
            }
            else if (replaceId != null && _currentEvent?.Id == replaceId)
            {
                _skipCurrent?.Cancel();
                _queue.Insert(0, item);
            }
            else
            {
                if (settings.QueueMode == QueueMode.Replace)
                {
                    _queue.Clear();
                    _skipCurrent?.Cancel();
                }
                else if (_queue.Count >= Math.Max(1, settings.MaxQueueLength))
                {
                    throw new InvalidOperationException("The overlay queue is full. Wait for the next event or cancel the last one.");
                }
                _queue.Add(item);
            }
            if (!_pumping)
            {
                _pumping = true;
                startLoop = true;
            }
        }

        OutputChanged();
        if (startLoop) _pumpTask = PumpAsync();
        return Task.FromResult(item.Id);
    }

    // Plays the queued overlays one by one until the queue is empty
    private async Task PumpAsync()
    {
        while (true)
        {
            QueuedEvent item;
            CancellationTokenSource cts;
            bool rehearsal;

            lock (_gate)
            {
                if (_queue.Count == 0)
                {
                    _pumping = false;
                    _currentEvent = null;
                    _skipCurrent = null;
                    return;
                }

                item = _queue[0];
                _queue.RemoveAt(0);
                cts = new CancellationTokenSource();
                _skipCurrent = cts;
                rehearsal = IsRehearsal;
            }

            var message = new ShowMessage
            {
                Id = item.Id,
                Key = item.Key,
                Layer = OverlayLayers.Event,
                DurationMs = item.DurationMs,
                Data = PlaceholderBuilder.Build(_match.State, item.Dummy, item.Extra),
                LiveStats = _stats.Snapshot(rehearsal)
            };
            lock (_gate) _currentEvent = message;
            var label = OverlayCatalog.All.FirstOrDefault(info => info.Key == item.Key)?.Label ?? item.Key;
            var player = item.Extra?.GetValueOrDefault("event.player.ign");
            _match.Record(string.IsNullOrWhiteSpace(player) ? label : $"{label} · {player}");
            OutputChanged();

            try
            {
                await _server.SendAsync("Show", message, rehearsal);
                await Task.Delay(item.DurationMs, cts.Token);
            }
            catch (OperationCanceledException) { /* cut short: that's fine */ }
            catch { /* sending failed: carry on with the queue */ }

            try { await _server.SendAsync("Hide", message.Id, rehearsal); }
            catch { }

            bool more;
            lock (_gate)
            {
                _currentEvent = null;
                _skipCurrent = null;
                cts.Dispose();
                more = _queue.Count > 0;
            }

            OutputChanged();

            // One after another: a short pause so the fade-out finishes. Replace mode goes straight on.
            if (more && _settings.Current.QueueMode == QueueMode.Sequential)
            {
                try { await Task.Delay(Math.Max(GapMs, OutDurationMs(item.Key) + 50)); }
                catch { }
            }
        }
    }

    // ================= Panic, undo, restore =================

    /// <summary>The panic button: hides everything. "Restore" can bring the base overlay back.</summary>
    public async Task HideAllAsync()
    {
        lock (_gate)
        {
            _queue.Clear();
            _skipCurrent?.Cancel();
            if (_baseEntry != null) _restoreEntry = _baseEntry;
            _base = null;
            _baseEntry = null;
        }

        _match.Record("Hid all graphics");
        OutputChanged();
        await SendAsync("Panic");
    }

    /// <summary>Clears everything without remembering it (used when the game state changes).</summary>
    public async Task ClearAllAsync()
    {
        lock (_gate)
        {
            _queue.Clear();
            _skipCurrent?.Cancel();
            _base = null;
            _baseEntry = null;
            _history.Clear();
            _restoreEntry = null;
            _staged = null;
        }

        OutputChanged();
        await SendAsync("HideAll");
    }

    /// <summary>Brings back the overlay that the panic button hid.</summary>
    public async Task RestoreAsync()
    {
        BaseEntry? entry;
        lock (_gate)
        {
            entry = _restoreEntry;
            _restoreEntry = null;
        }
        if (entry != null) await ShowBaseCoreAsync(entry);
    }

    /// <summary>
    /// Undo: removes the newest waiting overlay; otherwise cancels the one on screen;
    /// otherwise goes back to the previous base overlay (or hides it).
    /// </summary>
    public async Task CancelLastAsync()
    {
        BaseEntry? showAgain = null;
        var hideBase = false;

        lock (_gate)
        {
            if (_queue.Count > 0)
            {
                _queue.RemoveAt(_queue.Count - 1);
            }
            else if (_currentEvent != null)
            {
                _skipCurrent?.Cancel();
            }
            else if (_base != null && _history.Count > 0 && _history[^1].Undoable)
            {
                _history.RemoveAt(_history.Count - 1);
                if (_history.Count > 0) showAgain = _history[^1];
                else hideBase = true;
            }
        }

        _match.Record("Cancelled last overlay");
        if (showAgain != null) await ShowBaseCoreAsync(showAgain);
        else if (hideBase) await HideBaseAsync();
        else OutputChanged();

    }


    /// <summary>How long the exit animations of a designed overlay take (0 if it has none). Used for the queue pause.</summary>
    private int OutDurationMs(string key)
    {
        try
        {
            var json = _server.DesignProvider?.Invoke(key);
            if (json == null) return 0;

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("elements", out var elements)) return 0;

            var longest = 0.0;
            foreach (var element in elements.EnumerateArray())
            {
                if (!element.TryGetProperty("anim", out var anim) || anim.ValueKind != JsonValueKind.Object) continue;
                if (!anim.TryGetProperty("out", out var exit) || exit.ValueKind != JsonValueKind.Object) continue;

                var ms = exit.TryGetProperty("ms", out var m) && m.TryGetDouble(out var mv) ? mv : 400;
                var delay = exit.TryGetProperty("delay", out var d) && d.TryGetDouble(out var dv) ? dv : 0;
                longest = Math.Max(longest, ms + delay);
            }
            return (int)longest;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>The "Show for ... seconds" set in the editor for this overlay (null = use the default from Settings).</summary>
    private int? DesignDurationMs(string key)
    {
        try
        {
            var json = _server.DesignProvider?.Invoke(key);
            if (json == null) return null;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("durationMs", out var value) &&
                value.TryGetDouble(out var ms) && ms > 0)
            {
                return (int)Math.Clamp(ms, 300, 60000);
            }
        }
        catch
        {
            // fall back to the default
        }
        return null;
    }
}
