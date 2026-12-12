using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;

namespace MlbbOverlay.ViewModels;

public partial class IconFrameEditor : ObservableObject
{
    public ImageSlot? Artwork { get; init; }
    [ObservableProperty] private double _horizontal = 50;
    [ObservableProperty] private double _vertical = 50;
    [ObservableProperty] private double _zoom = 1;
    [ObservableProperty] private bool _fitWholeIcon;

    public void Load(string? value)
    {
        var parts = value?.Split(',');
        if (parts?.Length != 4) return;
        Horizontal = Read(parts[0], 0, 100, 50);
        Vertical = Read(parts[1], 0, 100, 50);
        Zoom = Read(parts[2], 1, 4, 1);
        FitWholeIcon = parts[3] == "contain";
    }

    private static double Read(string value, double min, double max, double fallback) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
        double.IsFinite(number) ? Math.Clamp(number, min, max) : fallback;

    public string? Encode() => Horizontal == 50 && Vertical == 50 && Zoom == 1 && !FitWholeIcon
        ? null : FormattableString.Invariant($"{Horizontal:0.##},{Vertical:0.##},{Zoom:0.###},{(FitWholeIcon ? "contain" : "cover")}");

    [RelayCommand]
    private void Reset() { Horizontal = Vertical = 50; Zoom = 1; FitWholeIcon = false; }
}
