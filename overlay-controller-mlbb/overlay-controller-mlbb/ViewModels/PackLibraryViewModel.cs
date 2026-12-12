using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

public partial class PackLibraryViewModel : PackImportViewModel
{
    private readonly Navigator _navigator;
    private readonly OverlayService _overlays;
    [ObservableProperty] private ListCollectionView _installed = new(Array.Empty<OverlayLibraryEntry>());
    [ObservableProperty] private OverlayLibraryEntry? _selected;
    [ObservableProperty] private string _searchText = "";
    public bool HasDesigns => Installed.SourceCollection.Cast<OverlayLibraryEntry>().Any();
    public string CountText => Installed.Count == 1 ? "1 design" : $"{Installed.Count} designs";

    public PackLibraryViewModel(Navigator navigator, OverlayService overlays, OverlayPackService packs,
        DialogService dialogs) : base(packs, dialogs)
    {
        _navigator = navigator;
        _overlays = overlays;
        Reload();
    }

    protected override void Reload()
    {
        Installed = new ListCollectionView(_overlays.GetLibraryEntries());
        Filter();
        OnPropertyChanged(nameof(HasDesigns));
    }

    partial void OnSearchTextChanged(string value) => Filter();

    private void Filter()
    {
        var term = SearchText.Trim();
        Installed.Filter = value => value is OverlayLibraryEntry item &&
            (item.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) || item.Key.Contains(term, StringComparison.OrdinalIgnoreCase));
        if (Selected == null || !Installed.Contains(Selected)) Selected = Installed.Cast<OverlayLibraryEntry>().FirstOrDefault();
        OnPropertyChanged(nameof(CountText));
    }

    [RelayCommand]
    private void OpenController() => _navigator.Navigate<TeamSetupViewModel>();
}