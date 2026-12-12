using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

public abstract partial class HeroListViewModel : ObservableObject
{
    protected readonly HeroService HeroService;
    private int _totalCount;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private ListCollectionView _heroes = new(Array.Empty<Hero>());
    public string StatusText => $"Showing {Heroes.Count} of {_totalCount} heroes";
    public virtual string EmptyText => string.IsNullOrWhiteSpace(SearchText)
        ? "Your hero database is empty. Add a hero or import a folder of artwork."
        : "No heroes match your search.";

    protected HeroListViewModel(HeroService heroes)
    {
        HeroService = heroes;
        Load();
    }

    protected void Load()
    {
        var roster = HeroService.GetAll();
        _totalCount = roster.Count;
        Heroes = new ListCollectionView(roster);
        Filter();
    }

    partial void OnSearchTextChanged(string value) => Filter();

    protected virtual bool IsAvailable(Hero hero) => true;

    protected void Filter()
    {
        var term = SearchText.Trim();
        Heroes.Filter = item => item is Hero hero && IsAvailable(hero) && hero.Name.Contains(term, StringComparison.OrdinalIgnoreCase);
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(EmptyText));
    }
}
