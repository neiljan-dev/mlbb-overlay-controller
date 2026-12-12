namespace MlbbOverlay.Models;

public record OverlayLibraryEntry(string Key, string DisplayName, string Layer, DateTime UpdatedAt)
{
    public string Playback => Layer == OverlayLayers.Base ? "Persistent" : "Timed event";
    public string InstalledText => $"Updated {DateTime.SpecifyKind(UpdatedAt, DateTimeKind.Utc).ToLocalTime():d}";
}
