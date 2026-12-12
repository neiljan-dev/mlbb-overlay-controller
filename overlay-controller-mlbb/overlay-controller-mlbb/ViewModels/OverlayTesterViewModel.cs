using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

/// <summary>Section 3 of the Controller: the overlays you added yourself, each with a Play button, and test mode.</summary>
public partial class OverlayTesterViewModel : ObservableObject, IRecipient<MatchChangedMessage>
{
    private readonly MatchStateService _match;
    private readonly GameActionService _actions;
    private readonly OverlayDirector _director;
    private readonly DialogService _dialogs;

    /// <summary>Only the custom overlays. The standard ones are triggered by the Game State buttons.</summary>
    public IReadOnlyList<OverlayInfo> Overlays { get; }

    public bool HasCustom => Overlays.Count > 0;
    public bool HasNoCustom => Overlays.Count == 0;

    /// <summary>Test mode: every overlay is filled with dummy data.</summary>
    public bool TestMode
    {
        get => _match.State.TestMode;
        set
        {
            if (_match.State.TestMode == value) return;
            _match.State.TestMode = value;
            OnPropertyChanged();

            WeakReferenceMessenger.Default.Send(new MatchChangedMessage());   // updates the red warning
            _ = _director.UpdateDataAsync();                                  // refresh what is on screen
        }
    }

    public OverlayTesterViewModel(MatchStateService match, GameActionService actions,
                                  OverlayDirector director, DialogService dialogs,
                                  OverlayService overlays)
    {
        _match = match;
        _actions = actions;
        _director = director;
        _dialogs = dialogs;

        Overlays = overlays.GetLibraryEntries()
            .Where(definition => OverlayCatalog.All.All(info => info.Key != definition.Key))
            .Select(definition => new OverlayInfo(definition.Key, definition.DisplayName, definition.Layer))
            .ToList();

        WeakReferenceMessenger.Default.RegisterAll(this);
    }

    public void Receive(MatchChangedMessage message) => OnPropertyChanged(nameof(TestMode));

    [RelayCommand]
    private async Task Play(OverlayInfo? info)
    {
        if (info == null) return;

        try { await _actions.PlayOverlayAsync(info, stage: true); }
        catch (Exception ex) { _dialogs.Error(ex.Message); }
    }
}