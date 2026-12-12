using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

/// <summary>The "OBS and Server" window: connection settings and test buttons.</summary>
public partial class ConnectionViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly OverlayDirector _director;
    private readonly DialogService _dialogs;

    public ObsService Obs { get; }
    public WebServerHost Server { get; }

    [ObservableProperty] private string _obsHost;
    [ObservableProperty] private string _obsPort;
    [ObservableProperty] private string _serverPort;
    [ObservableProperty] private bool _autoConnect;
    [ObservableProperty] private string _message = "";

    /// <summary>Filled by the window (a PasswordBox can't be bound directly).</summary>
    public string ObsPassword { get; set; }

    public string OverlayUrl => Server.Port != 0
        ? Server.OverlayUrl + "?source=Program"
        : $"http://127.0.0.1:{_settings.Current.ServerPort}/overlay?source=Program";

    public ConnectionViewModel(SettingsService settings, ObsService obs, WebServerHost server,
                               OverlayDirector director, DialogService dialogs)
    {
        _settings = settings;
        _director = director;
        _dialogs = dialogs;
        Obs = obs;
        Server = server;

        var s = settings.Current;
        _obsHost = s.ObsHost;
        _obsPort = s.ObsPort.ToString();
        _serverPort = s.ServerPort.ToString();
        _autoConnect = s.AutoConnectObs;
        ObsPassword = s.ObsPassword;
    }

    private static bool TryPort(string text, out int port) =>
        int.TryParse(text, out port) && port is >= 1 and <= 65535;

    [RelayCommand]
    private void SaveAndConnect()
    {
        if (!TryPort(ObsPort, out var obsPort))
        {
            Message = "The OBS port must be a number from 1 to 65535.";
            return;
        }
        if (!TryPort(ServerPort, out var serverPort))
        {
            Message = "The server port must be a number from 1 to 65535.";
            return;
        }

        var host = string.IsNullOrWhiteSpace(ObsHost) ? "127.0.0.1" : ObsHost.Trim();
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            Message = "Enter an OBS host name or IP address.";
            return;
        }
        var next = _settings.Current with
        {
            ObsHost = host, ObsPort = obsPort, ObsPassword = ObsPassword,
            AutoConnectObs = AutoConnect, ServerPort = serverPort
        };
        if (!_settings.TrySave(next, out var error, replacePassword: true))
        {
            Message = error;
            return;
        }
        var serverPortChanged = Server.Port != serverPort;

        Obs.ReconnectNow();

        Message = serverPortChanged
            ? "Saved. Restart the app for the new server port to apply (and update the URL in OBS)."
            : "Saved. Connecting to OBS...";
    }

    [RelayCommand]
    private void CopyUrl()
    {
        Message = _dialogs.TryCopyToClipboard(OverlayUrl) ? "URL copied." : "Clipboard busy. Select the URL and press Ctrl+C to copy it.";
    }

    [RelayCommand]
    private async Task ShowTestStays() =>
        await Run(() => _director.ShowAsync("test", OverlayLayers.Base, 0, dummyData: true), "Persistent test sent to the overlay output.");

    [RelayCommand]
    private async Task ShowTestThreeSeconds() =>
        await Run(() => _director.ShowAsync("test", OverlayLayers.Event, 3000, dummyData: true), "Three-second test sent to the overlay output.");

    [RelayCommand]
    private async Task HideAll() =>
        await Run(() => _director.HideAllAsync(), "All overlays hidden.");

    private async Task Run(Func<Task> action, string success)
    {
        try { await action(); Message = success; }
        catch (Exception ex) { Message = ex.Message; }
    }
}