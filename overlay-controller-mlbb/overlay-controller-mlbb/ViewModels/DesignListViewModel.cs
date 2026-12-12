using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

/// <summary>One line of the overlay list.</summary>
public record DesignListItem(string Key, string Label, string Layer, string Status, bool IsDesigned, bool IsCustom)
{
    public string DisplayLabel => Label.Replace(" (stays)", "");
    public string LayerText => Layer == OverlayLayers.Base ? "Persistent" : "Timed event";
    public string Playback => Layer == OverlayLayers.Base ? "Stays on screen until another overlay replaces it." : "Plays for a set duration through the event queue.";
    public string ResetText => IsCustom ? "Delete" : "Reset";
}

/// <summary>The Design x Animation screen: the list of all overlays, and overlay packs.</summary>
public partial class DesignListViewModel : PackImportViewModel
{
    private readonly Navigator _navigator;
    private readonly OverlayService _overlays;
    private readonly WebServerHost _server;
    private readonly MatchStateService _match;
    private readonly GameActionService _actions;

    public ObservableCollection<DesignListItem> Items { get; } = new();

    public ICollectionView VisibleItems { get; }

    [ObservableProperty]
    private string _searchText = "";

    public IReadOnlyList<string> Filters { get; } = ["All overlays", "Saved designs", "Custom overlays"];
    [ObservableProperty] private string _filter = "All overlays";
    [ObservableProperty] private DesignListItem? _selected;
    public string CountText => $"{VisibleItems.Cast<DesignListItem>().Count()} of {Items.Count} overlays";
    public IReadOnlyList<string> Scenarios { get; } = ["Standard", "Long names", "Missing artwork", "Blue draft", "Red draft"];
    [ObservableProperty] private string _scenario = "Standard";
    public bool CanExport => Items.Any(item => item.IsDesigned);

    partial void OnSearchTextChanged(string value) => FilterList();
    partial void OnFilterChanged(string value) => FilterList();
    private void FilterList()
    {
        VisibleItems.Refresh();
        if (Selected == null || !VisibleItems.Contains(Selected))
            Selected = VisibleItems.Cast<DesignListItem>().FirstOrDefault();
        OnPropertyChanged(nameof(CountText));
    }

    [RelayCommand]
    private void ClearFilters() { SearchText = ""; Filter = Filters[0]; }

    public DesignListViewModel(Navigator navigator, OverlayService overlays, OverlayPackService packs,
                               WebServerHost server, MatchStateService match, GameActionService actions,
                               DialogService dialogs) : base(packs, dialogs)
    {
        _navigator = navigator;
        _overlays = overlays;
        _server = server;
        _match = match;
        _actions = actions;

        VisibleItems = CollectionViewSource.GetDefaultView(Items);
        VisibleItems.Filter = value => value is DesignListItem item &&
            (Filter != "Saved designs" || item.IsDesigned) && (Filter != "Custom overlays" || item.IsCustom) &&
            (item.Label.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase) ||
             item.Key.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase));
        Reload();
    }

    protected override void Reload()
    {
        var previous = Selected?.Key;
        Items.Clear();
        var saved = _overlays.GetLibraryEntries().ToDictionary(o => o.Key);

        // The standard overlays first, then the ones you added yourself
        foreach (var info in OverlayCatalog.All)
            Items.Add(MakeItem(info.Key, info.Label, info.Layer, saved, false));

        foreach (var def in saved.Values.Where(d => OverlayCatalog.All.All(i => i.Key != d.Key)))
            Items.Add(MakeItem(def.Key, def.DisplayName, def.Layer, saved, true));
        Selected = Items.FirstOrDefault(item => item.Key == previous);
        FilterList();
        OnPropertyChanged(nameof(CanExport));
    }

    private static DesignListItem MakeItem(string key, string label, string layer,
                                           Dictionary<string, OverlayLibraryEntry> saved, bool custom)
    {
        var designed = saved.ContainsKey(key);
        var status = designed ? "Saved design"
                   : OverlayService.HasHandcodedFile(key) ? "Built-in graphic"
                   : "Empty canvas";
        return new DesignListItem(key, label, layer, status, designed, custom);
    }

    private void OpenEditor(string key, string label, string layer)
    {
        if (!_server.IsRunning)
        {
            _dialogs.Error("The overlay server is not running, so the editor can't load. Open Connections to check the server.");
            return;
        }

        _navigator.NavigateTo(new EditorViewModel(key, label, layer, this, _overlays,
                                                  _server, _match, _actions, _dialogs));
    }

    [RelayCommand]
    private void Edit(DesignListItem? item)
    {
        if (item != null) OpenEditor(item.Key, item.Label, item.Layer);
    }

    [RelayCommand]
    private void Add()
    {
        var overlay = _dialogs.NewOverlay(Items.Select(item => item.Key));
        if (overlay != null) OpenEditor(overlay.Key, overlay.Label, overlay.Layer);
    }

    public void ReturnFromEditor(string key)
    {
        Reload();
        var edited = Items.FirstOrDefault(item => item.Key == key);
        if (edited != null && VisibleItems.Contains(edited)) Selected = edited;
        _navigator.NavigateTo(this);
    }

    [RelayCommand]
    private void Reset(DesignListItem? item)
    {
        if (item == null) return;

        var question = item.IsCustom
            ? $"Delete the overlay \"{item.Label}\"?"
            : $"Remove your design of \"{item.Label}\"?\n\nThe overlay goes back to its hand-coded file, if available.";
        if (!_dialogs.Confirm(question, "Please confirm")) return;

        try
        {
            _overlays.Delete(item.Key);
            Reload();
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message);
        }
    }

    // ---------- Overlay packs ----------

    [RelayCommand]
    private void CheckPack()
    {
        try
        {
            var findings = BroadcastChecks.ForDesigns(_overlays.GetAll());
            _dialogs.Info(findings.Count == 0 ? "No pack issues found." : string.Join("\n", findings), "Pack check");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message); }
    }

    [RelayCommand]
    private async Task ExportPack()
    {
        if (IsBusy) return;
        if (!CanExport)
        {
            _dialogs.Info("There are no designed overlays to export yet.");
            return;
        }

        var findings = BroadcastChecks.ForDesigns(_overlays.GetAll());
        if (findings.Count > 0 && !_dialogs.Confirm(string.Join("\n", findings) + "\n\nContinue to export?", "Pack check")) return;

        var path = _dialogs.PickSaveFile(PackFilter, "overlays.mlbbpack");
        if (path == null) return;

        try
        {
            Feedback = "";
            OperationText = "Signing and exporting pack…";
            IsBusy = true;
            var result = await Task.Run(() => _packs.Export(path));
            var message = $"Exported {result.Overlays} designs and {result.Assets} media files to {path}";
            if (result.HeroArtElements > 0)
                message += "\nOn the broadcast PC, import the matching hero artwork in Heroes.";
            Feedback = message;
        }
        catch (Exception ex)
        {
            _dialogs.Error("Could not export the pack:\n\n" + ex.Message);
        }
        finally { IsBusy = false; }
    }
}
