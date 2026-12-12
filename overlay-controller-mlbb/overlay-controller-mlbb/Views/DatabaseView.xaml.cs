using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MlbbOverlay.ViewModels;

namespace MlbbOverlay.Views;

public partial class DatabaseView : UserControl
{
    public DatabaseView() => InitializeComponent();
    private void EditRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(HeroTable, source) is DataGridRow &&
            DataContext is DatabaseViewModel model) model.EditHeroCommand.Execute(model.SelectedHero);
    }
}