using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

public partial class BracketViewModel(Navigator navigator) : ObservableObject
{
    [RelayCommand]
    private void Back() => navigator.Navigate<MainMenuViewModel>();
}
