using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

public partial class MainMenuViewModel : ObservableObject
{
    private readonly Navigator _navigator;

    private readonly DialogService _dialogs;

    public MainMenuViewModel(Navigator navigator, DialogService dialogs)
    {
        _navigator = navigator;
        _dialogs = dialogs;
    }

    [RelayCommand]
    private void OpenController() => _navigator.Navigate<TeamSetupViewModel>();

    [RelayCommand]
    private void OpenDatabase() => _navigator.Navigate<DatabaseViewModel>();

    [RelayCommand]
    private void OpenDesign() => _navigator.Navigate<DesignListViewModel>();

    [RelayCommand]
    private void OpenAbout() => _dialogs.Info("Creator: Neiljan", "About");

    [RelayCommand]
    private void OpenBracket() => _navigator.Navigate<BracketViewModel>();
}
