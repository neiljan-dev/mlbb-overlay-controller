using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

public abstract partial class PackImportViewModel : ObservableObject
{
    protected const string PackFilter = "Overlay pack (*.mlbbpack)|*.mlbbpack";
    protected readonly OverlayPackService _packs;
    protected readonly DialogService _dialogs;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _operationText = "";

    [ObservableProperty] private string _feedback = "";

    protected PackImportViewModel(OverlayPackService packs, DialogService dialogs)
    {
        _packs = packs;
        _dialogs = dialogs;
    }

    protected abstract void Reload();

    [RelayCommand]
    private async Task ImportPack()
    {
        var path = _dialogs.PickOpenFile(PackFilter);
        if (path != null) await ImportFileAsync(path);
    }

    public async Task ImportFileAsync(string path)
    {
        if (IsBusy) return;
        try
        {
            Feedback = "";
            OperationText = "Checking overlay pack…";
            IsBusy = true;
            var info = await Task.Run(() => _packs.Inspect(path));
            var overwrite = false;

            var conflicts = info.Overlays.Where(o => o.Exists).ToList();
            if (conflicts.Count > 0)
            {
                var names = string.Join(", ", conflicts.Take(8).Select(o => o.Name));
                if (conflicts.Count > 8) names += ", ...";

                var choice = _dialogs.ChoosePackConflict(conflicts.Count, names);
                if (choice == null) return;
                overwrite = choice.Value;
            }

            OperationText = "Importing overlay pack…";
            var result = await Task.Run(() => _packs.Import(path, overwrite));
            Reload();
            Feedback = $"Import complete. Installed {result.Imported} designs and {result.Assets} media files. Skipped {result.Skipped} existing designs.";
        }
        catch (Exception ex)
        {
            _dialogs.Error("Could not import the pack:\n\n" + ex.Message);
        }
        finally { IsBusy = false; }
    }
}
