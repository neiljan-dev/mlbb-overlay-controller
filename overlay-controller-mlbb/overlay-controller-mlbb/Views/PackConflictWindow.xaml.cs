using System.Windows;

namespace MlbbOverlay.Views;

public partial class PackConflictWindow : Window
{
    public bool ReplaceExisting { get; private set; }
    public PackConflictWindow(int count, string names)
    {
        InitializeComponent();
        Prompt.Text = count == 1 ? "One design is already installed." : $"{count} designs are already installed.";
        Names.Text = names;
    }
    private void Keep_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Replace_Click(object sender, RoutedEventArgs e) { ReplaceExisting = true; DialogResult = true; }
}