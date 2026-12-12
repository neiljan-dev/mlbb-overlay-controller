namespace MlbbOverlay.Models;

public enum QueueMode { Sequential, Replace }

/// <summary>Saved in %AppData%\MlbbOverlay\settings.json.</summary>
public record AppSettings
{
    public string ObsHost { get; set; } = "127.0.0.1";
    public int ObsPort { get; set; } = 4455;
    public string ObsPassword { get; set; } = "";
    public bool AutoConnectObs { get; set; } = true;
#if CLIENT
    public const int DefaultServerPort = 5056;
#else
    public const int DefaultServerPort = 5055;
#endif
    public int ServerPort { get; set; } = DefaultServerPort;

    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 720;
    public bool WindowMaximized { get; set; }

    // Queue for the short overlays (turtle, lord, kills, win)
    public QueueMode QueueMode { get; set; } = QueueMode.Sequential;
    public int EventDurationMs { get; set; } = 2000;
    public int MaxQueueLength { get; set; } = 10;

    // Hotkeys: action id -> key text such as "Ctrl+Z". Empty text = no key. Missing = the default.
    public Dictionary<string, string> Hotkeys { get; set; } = new();
}