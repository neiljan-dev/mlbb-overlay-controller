using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

public partial class DatabaseViewModel : HeroListViewModel
{
    private readonly BulkImportService _import;
    private readonly DialogService _dialogs;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditHeroCommand), nameof(DeleteHeroCommand))]
    private Hero? _selectedHero;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEditing))] private HeroEditViewModel? _editor;
    public bool IsEditing => Editor != null;
    private bool HasHero(Hero? hero) => hero != null;

    public DatabaseViewModel(HeroService heroes,
                             BulkImportService import, DialogService dialogs) : base(heroes)
    {
        _import = import;
        _dialogs = dialogs;
    }

    [RelayCommand]
    private void AddHero()
    {
        OpenEditor(null);
    }

    [RelayCommand(CanExecute = nameof(HasHero))]
    private void EditHero(Hero? hero)
    {
        if (hero == null) return;
        OpenEditor(hero);
    }

    private void OpenEditor(Hero? hero)
    {
        if (Editor != null) return;
        Editor = new HeroEditViewModel(hero, HeroService, _dialogs);
        Editor.CloseRequested += saved =>
        {
            Editor = null;
            if (saved) Load();
        };
    }

    [RelayCommand(CanExecute = nameof(HasHero))]
    private void DeleteHero(Hero? hero)
    {
        if (hero == null) return;
        if (!_dialogs.Confirm($"Delete \"{hero.Name}\" and its images?")) return;

        try
        {
            HeroService.Delete(hero.Id);
            Load();
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message);
        }
    }

    [RelayCommand]
    private async Task ImportFolder()
    {
        var folder = _dialogs.PickFolder();
        if (folder == null) return;

        try
        {
            IsBusy = true;
            var result = await Task.Run(() => _import.Import(folder));
            Load();

            var message = $"Created: {result.Created}\nUpdated: {result.Updated}\nSkipped files: {result.Skipped.Count}";
            if (result.Skipped.Count > 0)
            {
                message += "\n\nSkipped (name must look like Layla_icon.png):\n"
                           + string.Join("\n", result.Skipped.Take(15));
                if (result.Skipped.Count > 15) message += "\n...";
            }
            _dialogs.Info(message, "Import finished");
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void TestPicker()
    {
        var picked = _dialogs.ShowHeroPicker(new HeroPickerViewModel(HeroService));
        if (picked != null) _dialogs.Info($"You picked: {picked.Name} ({picked.Role})", "Picker test");
    }
}