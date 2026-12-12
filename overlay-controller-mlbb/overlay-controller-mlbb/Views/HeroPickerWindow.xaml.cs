using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MlbbOverlay.Models;
using MlbbOverlay.ViewModels;

namespace MlbbOverlay.Views;

public partial class HeroPickerWindow : Window
{
    private readonly HeroPickerViewModel _model;

    public HeroPickerWindow(HeroPickerViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _model = viewModel;
        viewModel.CloseRequested += picked => DialogResult = picked;
        SearchBox.PreviewKeyDown += ChooseKey;
    }

    private void ChooseKey(object sender, KeyEventArgs e)
    {
        if (Choices.Items.Count == 0) return;
        if (sender == SearchBox && e.Key == Key.Down)
        {
            Choices.SelectedIndex = 0;
            (Choices.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && (Choices.SelectedItem ?? Choices.Items[0]) is Hero hero)
        {
            e.Handled = true;
            _model.PickCommand.Execute(hero);
        }
    }

    private void ChooseRow(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(Choices, source) is ListBoxItem { Content: Hero hero })
            _model.PickCommand.Execute(hero);
    }
}