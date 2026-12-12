using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly DialogService _dialogs;
    private readonly IServiceProvider _provider;
    private INotifyPropertyChanged? _screen;
    private bool _returnToController;

    [ObservableProperty] private bool _isReady;
    public Navigator Navigator { get; }
    public ObsService Obs { get; }
    public WebServerHost Server { get; }
    public AutoSaveService AutoSave { get; }
#if CLIENT
    public string EditionTitle => "Broadcast";
    public bool ShowNavigation => true;
#else
    public string EditionTitle => "Design x Animation";
    public bool ShowNavigation => false;
#endif
    public bool CanSwitch => IsReady && Navigator.CurrentViewModel is not
        (DatabaseViewModel { IsBusy: true } or DatabaseViewModel { IsEditing: true } or PackImportViewModel { IsBusy: true } or ControllerViewModel { IsRehearsal: true });
    public string ActiveSection => Navigator.CurrentViewModel switch
    {
#if !CLIENT
        EditorViewModel => "Editor",
#endif
        TeamSetupViewModel or ControllerViewModel => "Match",
        DatabaseViewModel => "Heroes",
        BracketViewModel => "Bracket",
        _ => "Packs"
    };

    public MainViewModel(Navigator navigator, ObsService obs, WebServerHost server,
                         DialogService dialogs, IServiceProvider provider, AutoSaveService autoSave)
    {
        Navigator = navigator;
        Obs = obs;
        Server = server;
        AutoSave = autoSave;
        _dialogs = dialogs;
        _provider = provider;
        navigator.PropertyChanged += (_, _) =>
        {
            if (_screen != null) _screen.PropertyChanged -= ScreenChanged;
            _screen = navigator.CurrentViewModel;
            if (_screen != null) _screen.PropertyChanged += ScreenChanged;
            if (_screen is TeamSetupViewModel or ControllerViewModel)
                _returnToController = _screen is ControllerViewModel;
            OnPropertyChanged(nameof(ActiveSection));
            OnPropertyChanged(nameof(CanSwitch));
        };
    }

    partial void OnIsReadyChanged(bool value) => OnPropertyChanged(nameof(CanSwitch));

    private void ScreenChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(PackImportViewModel.IsBusy) or nameof(DatabaseViewModel.IsEditing)) OnPropertyChanged(nameof(CanSwitch));
    }

    [RelayCommand]
    private void OpenSection(string section)
    {
        if (!ShowNavigation || !CanSwitch || section == ActiveSection) return;
        if (Navigator.CurrentViewModel is TeamSetupViewModel setup) setup.KeepDraft();
        switch (section)
        {
#if CLIENT
            case "Packs": Navigator.Navigate<PackLibraryViewModel>(); break;
#endif
            case "Match":
                if (_returnToController) Navigator.Navigate<ControllerViewModel>();
                else Navigator.Navigate<TeamSetupViewModel>();
                break;
            case "Heroes": Navigator.Navigate<DatabaseViewModel>(); break;
            case "Bracket": Navigator.Navigate<BracketViewModel>(); break;
        }
    }

    [RelayCommand]
    private void OpenConnection() =>
        _dialogs.ShowConnection(_provider.GetRequiredService<ConnectionViewModel>());

    [RelayCommand]
    private void About() => _dialogs.ShowAbout();
}
