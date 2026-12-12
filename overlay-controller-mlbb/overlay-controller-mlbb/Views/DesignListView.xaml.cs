using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MlbbOverlay.ViewModels;

namespace MlbbOverlay.Views;

public partial class DesignListView : UserControl
{
    public DesignListView()
    {
        InitializeComponent();
        PackDrop.Attach(this);
        Loaded += (_, _) => RevealSelection();
        OverlayList.SelectionChanged += (_, _) => RevealSelection();
    }

    private void RevealSelection()
    {
        if (OverlayList.SelectedItem is { } selected)
            Dispatcher.InvokeAsync(() => { if (IsLoaded && OverlayList.SelectedItem == selected) OverlayList.ScrollIntoView(selected); });
    }

    private void OpenRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(OverlayList, source) is ListBoxItem { Content: DesignListItem item } &&
            DataContext is DesignListViewModel library)
            library.EditCommand.Execute(item);
    }
}