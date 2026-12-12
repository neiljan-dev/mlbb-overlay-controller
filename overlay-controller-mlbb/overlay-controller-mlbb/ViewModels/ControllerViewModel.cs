using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

/// <summary>The Controller screen. Section 1 = Hero Selection, 2 = Game State, 3 = Overlay Animation.</summary>
public partial class ControllerViewModel : ObservableObject, IRecipient<MatchChangedMessage>
{
    private readonly Navigator _navigator;
    private readonly MatchStateService _match;
    private readonly GameActionService _actions;
    private readonly DialogService _dialogs;
    private readonly IServiceProvider _provider;

    private readonly WebServerHost _server;
    private readonly BroadcastChecks _checks;
    private readonly ObsService _obs;
    public bool IsRehearsal => Director.IsRehearsal;
    public string RehearsalButton => IsRehearsal ? "End rehearsal" : "Start rehearsal";
    public string RehearsalBanner => IsRehearsal ? "REHEARSAL   ·   Private output and sample match" : "";
    public bool CanEditTeams => !IsRehearsal;
    public ShowMessage? StagedGraphic => Director.StagedGraphic;
    public bool HasNextMatch => !string.IsNullOrWhiteSpace(_match.State.NextFixture);
    public bool HasNextGraphic => Director.StagedKey != null;
    public string SourceStatus => IsRehearsal ? "Private rehearsal output" :
        _server.Clients.StatusFor(Director.CurrentGraphic?.Id, Director.CurrentGraphic?.Layer);
    public string NextGraphicLabel => Director.StagedKey is { } key ? Name(key) : "Nothing staged";
    public IReadOnlyList<string> RecentActions => _match.State.BroadcastLog.Take(20)
        .Select(entry => $"{entry.At:t}   {entry.Text}").ToArray();

    private string Name(string? key) => key == null ? "None" :
        OverlayCatalog.All.Concat(OverlayTester.Overlays).FirstOrDefault(item => item.Key == key)?.Label.Replace(" (stays)", "") ?? key;

    public HeroSelectionViewModel HeroSelection { get; }
    public GameStateViewModel GameState { get; }
    public OverlayTesterViewModel OverlayTester { get; }
    public HotkeyService Hotkeys { get; }
    public OverlayDirector Director { get; }
    public string OutputSummary
    {
        get
        {
            var output = Director.Output;
            return $"Base   {Name(output.Base)}     ·     Event   {Name(output.Event)}     ·     Waiting   {output.Waiting}";
        }
    }
    public string MatchSummary => $"{_match.State.Team1.Name}  vs  {_match.State.Team2.Name}";
    public string SeriesSummary => $"{_match.State.Format}   ·   Game {_match.State.GameNumber}   ·   Series {_match.State.SeriesScore1} – {_match.State.SeriesScore2}";

    /// <summary>A red warning while test mode is on, so you never forget it during a live stream.</summary>
    public string TestModeBanner => _match.State.TestMode ? IsRehearsal ? "Sample placeholders are active in rehearsal." : "Sample data is active for broadcast overlays." : "";

    public ControllerViewModel(Navigator navigator, HeroSelectionViewModel heroSelection,
                               GameStateViewModel gameState, OverlayTesterViewModel overlayTester,
                               MatchStateService match, HotkeyService hotkeys, GameActionService actions,
                               DialogService dialogs, IServiceProvider provider, OverlayDirector director, WebServerHost server, BroadcastChecks checks, ObsService obs)
    {
        _navigator = navigator;
        _match = match;
        _actions = actions;
        _dialogs = dialogs;
        _provider = provider;
        _server = server;
        _checks = checks;
        _obs = obs;
        hotkeys.SetHandlers(new Dictionary<string, Action> { ["take"] = () => { if (HasNextGraphic) TakeCommand.Execute(null); } });

        HeroSelection = heroSelection;
        GameState = gameState;
        OverlayTester = overlayTester;
        Hotkeys = hotkeys;
        Director = director;
        System.ComponentModel.PropertyChangedEventManager.AddHandler(director, OnOutputChanged, nameof(OverlayDirector.Output));

        WeakReferenceMessenger.Default.RegisterAll(this);
    }

    private void OnOutputChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(OutputSummary));
        OnPropertyChanged(nameof(StagedGraphic));
        OnPropertyChanged(nameof(HasNextGraphic));
        OnPropertyChanged(nameof(NextGraphicLabel));
        OnPropertyChanged(nameof(RecentActions));
        RefreshSourceStatus();
        HeroSelection.RefreshTurn();
    }

    public void Receive(MatchChangedMessage message)
    {
        OnPropertyChanged(nameof(RecentActions));
        OnPropertyChanged(nameof(TestModeBanner));
        OnPropertyChanged(nameof(MatchSummary));
        OnPropertyChanged(nameof(SeriesSummary));
    }

    private async Task Run(Func<Task> action, string message)
    {
        try
        {
            await action();
            Hotkeys.Flash(message);
        }
        catch (Exception ex)
        {
            _dialogs.Error(ex.Message);
        }
    }

    [RelayCommand]
    private async Task HideAll() => await Run(() => _actions.PanicAsync(), "All overlays hidden. (Restore brings the overlay back.)");

    [RelayCommand]
    private async Task CancelLast() => await Run(() => _actions.CancelLastAsync(), "Cancelled the last overlay.");

    [RelayCommand]
    private async Task Restore() => await Run(() => _actions.RestoreAsync(), "Overlay restored.");

    [RelayCommand]
    private void OpenSettings() =>
        _dialogs.ShowControllerSettings(_provider.GetRequiredService<ControllerSettingsViewModel>());

    internal void RefreshSourceStatus() => OnPropertyChanged(nameof(SourceStatus));

    [RelayCommand]
    private Task Take() => Run(Director.TakeAsync, "Graphic sent to output.");

    [RelayCommand]
    private void StageNextMatch() => Director.Stage("nextmatch.ov", () => new()
    {
        ["next.match"] = _match.State.NextFixture ?? ""
    });

    [RelayCommand]
    private void Discard() => Director.ClearStage();

    [RelayCommand]
    private async Task Preflight()
    {
        try
        {
            var findings = _checks.ForMatch(_match.State);
            var obs = await _obs.CheckBrowserSourceAsync(_server);
            var details = findings.Count == 0 ? "Match assets passed preflight." : string.Join("\n", findings);
            _dialogs.Info(obs + "\n\n" + details, "Broadcast preflight");
        }
        catch (Exception ex) { _dialogs.Error(ex.Message); }
    }

    [RelayCommand]
    private async Task ToggleRehearsal()
    {
        var returnToSetup = Director.RehearsalStartedFromSetup;
        try
        {
            if (IsRehearsal) await Director.EndRehearsalAsync();
            else
            {
                Director.StartRehearsal();
                await _actions.EnsureStateOverlayAsync();
            }
        }
        catch (Exception ex) { _dialogs.Error(ex.Message); }
        if (returnToSetup && !IsRehearsal) _navigator.Navigate<TeamSetupViewModel>();
        else _navigator.Navigate<ControllerViewModel>();
    }

    [RelayCommand]
    private async Task EditSeriesScore()
    {
        var state = _match.State;
        var scores = _dialogs.ShowNumbers("Series score", state.Team1.Name, state.SeriesScore1, state.Team2.Name, state.SeriesScore2);
        if (scores == null) return;
        var (first, second) = scores.Value;
        if (first > state.GamesToWin || second > state.GamesToWin || Math.Min(first, second) == state.GamesToWin ||
            (state.CurrentGameWinner == 1 && first == 0) || (state.CurrentGameWinner == 2 && second == 0))
        {
            _dialogs.Info("Enter a valid score for this series. The recorded game winner must have at least one point. Correct the game winner first if needed.");
            return;
        }
        state.SeriesScore1 = first;
        state.SeriesScore2 = second;
        _match.Record($"Corrected series score · {first}–{second}");
        Receive(new MatchChangedMessage());
        await Director.UpdateDataAsync();
    }

    [RelayCommand]
    private async Task NextGame()
    {
        if (_match.State.CurrentGameWinner == null)
        {
            _dialogs.Info("Record the game winner before starting the next game.");
            return;
        }
        if (Math.Max(_match.State.SeriesScore1, _match.State.SeriesScore2) >= _match.State.GamesToWin)
        {
            _dialogs.Info(_match.State.Fixture == null ? "The series is complete." : "The series is complete. Publish the result from Bracket.");
            return;
        }
        if (!_dialogs.Confirm("Start the next game, swap sides, and clear the current draft?")) return;
        try
        {
            await _actions.StartNextGameAsync();
            _navigator.Navigate<ControllerViewModel>();
        }
        catch (Exception ex) { _dialogs.Error(ex.Message); }
    }

    [RelayCommand]
    private void Back() => _navigator.Navigate<TeamSetupViewModel>();
}
