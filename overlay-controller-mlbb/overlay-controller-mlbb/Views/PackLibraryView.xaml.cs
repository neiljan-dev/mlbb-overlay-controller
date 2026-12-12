using System.Windows.Controls;

namespace MlbbOverlay.Views;

public partial class PackLibraryView : UserControl
{
    public PackLibraryView()
    {
        InitializeComponent();
        PackDrop.Attach(this);
    }
}