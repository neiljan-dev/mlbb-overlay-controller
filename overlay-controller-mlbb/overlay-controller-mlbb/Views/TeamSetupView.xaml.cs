using System.Windows;
using System.Windows.Controls;

namespace MlbbOverlay.Views;

public partial class TeamSetupView : UserControl
{
    public TeamSetupView()
    {
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            bool stacked = ActualWidth < 840;
            TeamPanels.Columns = stacked ? 1 : 2;
            FirstTeam.Margin = stacked ? new Thickness(0, 0, 0, 12) : new Thickness(0, 0, 8, 0);
            SecondTeam.Margin = stacked ? new Thickness(0) : new Thickness(8, 0, 0, 0);
        };
    }
}