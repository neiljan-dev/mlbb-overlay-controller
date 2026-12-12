using System.Windows;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using OBSWebsocketDotNet;

namespace MlbbOverlay.Services;

public enum ObsStatus { Disconnected, Connecting, Connected }

/// <summary>Connects to OBS (WebSocket v5), keeps retrying, and reports the status for the green/red dot.</summary>
public partial class ObsService : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly object _gate = new();
    private OBSWebsocket? _obs;
    private CancellationTokenSource? _cts;

    [ObservableProperty] private ObsStatus _status = ObsStatus.Disconnected;
    [ObservableProperty] private string _statusText = "OBS: not connected";

    public ObsService(SettingsService settings)
    {
        _settings = settings;
    }

    /// <summary>Starts the background loop that (re)connects every 4 seconds while OBS is not connected.</summary>
    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                if (_settings.Current.AutoConnectObs && Status != ObsStatus.Connected)
                    TryConnect(showConnecting: false);

                try { await Task.Delay(TimeSpan.FromSeconds(4), token); }
                catch (OperationCanceledException) { break; }
            }
        });
    }

    public Task<string> CheckBrowserSourceAsync(WebServerHost server) => Task.Run(() =>
    {
        var obs = Volatile.Read(ref _obs);
        if (obs == null || !obs.IsConnected)
            return "OBS WebSocket is disconnected. Source configuration could not be checked.";
        try
        {
            var scene = obs.GetCurrentProgramScene();
            var results = new List<string>();
            foreach (var input in obs.GetInputList("browser_source"))
            {
                var settings = obs.GetInputSettings(input.InputName).Settings;
                if (!Uri.TryCreate((string?)settings["url"], UriKind.Absolute, out var url) ||
                    url.Scheme != Uri.UriSchemeHttp || !url.IsLoopback || url.Port != server.Port || url.AbsolutePath.TrimEnd('/') != "/overlay") continue;
                var name = System.Web.HttpUtility.ParseQueryString(url.Query)["source"];
                var active = obs.GetSourceActive(input.InputName).VideoActive;
                var connected = !string.IsNullOrWhiteSpace(name) && server.Clients.HasSource(name);
                var status = active ? "active" : "inactive";
                var page = connected ? "named browser page connected" : "named browser page not connected";
                results.Add($"{input.InputName} · {status} · {page}");
            }

            return results.Count == 0
                ? $"OBS program scene: {scene}. No browser input uses this app's overlay URL."
                : $"OBS program scene: {scene}\n" + string.Join("\n", results);
        }
        catch (Exception ex) { return "OBS source check failed. " + ex.Message.Split('\n')[0]; }
    });

    public Task<(string SceneName, BitmapSource Image)?> CaptureProgramPreviewAsync() =>
        Task.Run<(string SceneName, BitmapSource Image)?>(() =>
        {
            var obs = Volatile.Read(ref _obs);
            if (obs is not { IsConnected: true }) return null;

            var scene = obs.GetCurrentProgramScene();
            var screenshot = obs.GetSourceScreenshot(scene, "jpg", imageWidth: 640, imageHeight: 360, imageCompressionQuality: 75);
            // OBS sends a data URL. The decoder only needs the base64 payload.
            var payload = screenshot[(screenshot.IndexOf(',') + 1)..];
            using var stream = new MemoryStream(Convert.FromBase64String(payload));
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();

            return obs.IsConnected && ReferenceEquals(obs, Volatile.Read(ref _obs)) ? (scene, frame) : null;
        });

    public void Stop()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            Drop();
        }
    }

    /// <summary>Connects right now using the saved settings (used by "Save and connect").</summary>
    public void ReconnectNow() => Task.Run(() => TryConnect(showConnecting: true));

    private void TryConnect(bool showConnecting)
    {
        var s = _settings.Current;

        lock (_gate)
        {
            if (_cts == null) return;
            Drop();

            var obs = new OBSWebsocket();
            _obs = obs;

            // Ignore events from an old connection attempt (ReferenceEquals check)
            obs.Connected += (_, _) =>
            {
                SetStatus(obs, ObsStatus.Connected, "OBS: connected");
            };
            obs.Disconnected += (_, _) =>
            {
                SetStatus(obs, ObsStatus.Disconnected, _settings.Current.AutoConnectObs
                    ? "OBS: disconnected · retrying" : "OBS: disconnected");
            };

            if (showConnecting) SetStatus(obs, ObsStatus.Connecting, "OBS: connecting...");

            try
            {
                obs.ConnectAsync(new UriBuilder("ws", s.ObsHost, s.ObsPort).Uri.AbsoluteUri, s.ObsPassword);
            }
            catch (Exception ex)
            {
                SetStatus(obs, ObsStatus.Disconnected, "OBS: " + ex.Message.Split('\n')[0]);
            }
        }
    }

    // Closes the current connection (caller holds the lock)
    private void Drop()
    {
        var old = _obs;
        _obs = null;
        if (old == null) return;
        try { old.Disconnect(); } catch { /* was never connected */ }
    }

    // Events arrive on background threads, so change the properties on the UI thread
    private void SetStatus(OBSWebsocket source, ObsStatus status, string text)
    {
        void Apply()
        {
            if (!ReferenceEquals(source, Volatile.Read(ref _obs))) return;
            Status = status;
            StatusText = text;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess()) Apply();
        else dispatcher.BeginInvoke(Apply);
    }
}
