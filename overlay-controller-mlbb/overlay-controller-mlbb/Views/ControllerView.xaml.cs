using System.Windows;
using System.Windows.Controls;

namespace MlbbOverlay.Views;

public partial class ControllerView : UserControl
{
    public ControllerView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdatePanels();
        DraftTab.Checked += (_, _) => UpdatePanels();
        ActionsTab.Checked += (_, _) => UpdatePanels();
    }
    private void UpdatePanels()
    {
        bool compact = ActualWidth < 1060;
        CompactBar.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        DraftPanel.Visibility = !compact || DraftTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ActionPanel.Visibility = !compact || ActionsTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(ActionPanel, compact ? 0 : 2);
        Grid.SetColumnSpan(ActionPanel, compact ? 3 : 1);
        Grid.SetColumnSpan(DraftPanel, compact ? 3 : 1);
    }
}
