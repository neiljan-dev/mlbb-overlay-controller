using System.Text.RegularExpressions;
using System.Windows;
using MlbbOverlay.Models;

namespace MlbbOverlay.Views;

public partial class NewOverlayWindow : Window
{
    private readonly HashSet<string> _keys;
    public OverlayInfo? Result { get; private set; }

    public NewOverlayWindow(IEnumerable<string> keys)
    {
        InitializeComponent();
        _keys = keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var suggested = "";
        OverlayName.TextChanged += (_, _) =>
        {
            if (OverlayKey.Text != suggested) return;
            suggested = Regex.Replace(OverlayName.Text.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            OverlayKey.Text = suggested;
        };
        Loaded += (_, _) => OverlayName.Focus();
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var name = OverlayName.Text.Trim();
        var key = OverlayKey.Text.Trim().ToLowerInvariant();
        if (name.Length == 0) { Problem.Text = "Enter a name for this overlay."; OverlayName.Focus(); return; }
        if (!Regex.IsMatch(key, @"^[a-z0-9][a-z0-9._-]*$"))
        {
            Problem.Text = "Start the key with a letter or digit. Use letters, digits, dots, dashes or underscores.";
            OverlayKey.Focus();
            return;
        }
        if (_keys.Contains(key)) { Problem.Text = "That key is in use. Enter a different key."; OverlayKey.Focus(); return; }
        Result = new OverlayInfo(key, name, Persistent.IsChecked == true ? OverlayLayers.Base : OverlayLayers.Event);
        DialogResult = true;
    }
}