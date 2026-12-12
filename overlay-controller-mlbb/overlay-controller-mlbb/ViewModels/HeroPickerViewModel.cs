using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

/// <summary>The "choose a hero" window with a search bar. Reused in Hero Selection (Milestone 5).</summary>
public partial class HeroPickerViewModel : HeroListViewModel
{
    public Hero? Result { get; private set; }

    public event Action<bool>? CloseRequested;

    private readonly HashSet<int>? _used;
    public HeroPickerViewModel(HeroService heroes, IEnumerable<int>? used = null) : base(heroes)
    {
        _used = used?.ToHashSet();
        Filter();
    }

    protected override bool IsAvailable(Hero hero) => _used?.Contains(hero.Id) != true;
    public override string EmptyText => _used?.Count > 0 ? "No available heroes match. Picked and banned heroes are excluded." : base.EmptyText;

    [RelayCommand]
    private void Pick(Hero? hero)
    {
        if (hero == null) return;
        Result = hero;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);
}