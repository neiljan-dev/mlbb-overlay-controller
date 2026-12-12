using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

/// <summary>Section 1 of the Controller: pick and ban heroes for both teams.</summary>
public partial class HeroSelectionViewModel : ObservableObject
{
    private readonly MatchStateService _match;
    private readonly HeroService _heroes;
    private readonly DialogService _dialogs;
    private readonly OverlayDirector _director;

    public TeamDraftViewModel Team1 { get; }
    public TeamDraftViewModel Team2 { get; }
    public IEnumerable<int> BanCounts { get; } = Enumerable.Range(0, DraftState.MaxBans + 1).ToList();

    [ObservableProperty]
    private int _bansPerTeam;

    public IReadOnlyList<string> Phases { get; } = ["Ban", "Pick"];
    public IReadOnlyList<string> Sides { get; } = ["Blue", "Red"];
    [ObservableProperty] private string _phase = "Ban";
    [ObservableProperty] private string _side = "Blue";
    [ObservableProperty] private string _slotNumbers = "1";

    private DraftState Draft => _match.State.Draft;
    public bool AutoAdvance
    {
        get => Draft.AutoAdvance;
        set { Draft.AutoAdvance = value; OnPropertyChanged(); }
    }
    public int Seconds
    {
        get => Draft.TurnSeconds;
        set { Draft.TurnSeconds = Math.Clamp(value, 1, 3600); OnPropertyChanged(); }
    }
    public string TurnStatus => Draft.Turn.IsActive
        ? $"{_match.State.SideOf(Draft.Turn.Team)} {Draft.Turn.Phase} · slots {string.Join(", ", Draft.Turn.Slots)} · {(Draft.Turn.EndMs.HasValue ? "clock running" : "clock paused")}"
        : Draft.Turn.Phase == "complete" ? "Draft complete" : "Waiting for turn";

    public int? ClockSeconds
    {
        get
        {
            var turn = Draft.Turn;
            if (!turn.IsActive) return null;
            var remaining = turn.EndMs is long end ? end - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : turn.RemainingMs;
            return (int)Math.Ceiling(Math.Clamp(remaining, 0, turn.DurationMs) / 1000d);
        }
    }
    public bool ClockRunning => Draft.Turn.IsActive && Draft.Turn.EndMs.HasValue;

    private List<HeroSnapshot?> Heroes(string phase, int team) => phase == "pick"
        ? _match.State.PicksOf(team) : team == 1 ? Draft.Bans1 : Draft.Bans2;

    private bool InDraft()
    {
        if (_match.State.CurrentState == GameState.DraftPick) return true;
        _dialogs.Info("Select Draft in the match controls first.", "Draft turn");
        return false;
    }

    [RelayCommand]
    private void StartTurn()
    {
        if (!InDraft()) return;
        var phase = Phase == "Pick" ? "pick" : "ban";
        var team = (Side == "Blue") == _match.State.BlueIsTeam1 ? 1 : 2;
        var slots = SlotNumbers.Split(',', StringSplitOptions.TrimEntries)
            .Select(token => int.TryParse(token, out var n) ? n : 0).Distinct().ToArray();
        var limit = phase == "pick" ? 5 : Draft.BansPerTeam;
        if (slots.Any(n => n < 1 || n > limit || Heroes(phase, team)[n - 1] != null))
        {
            _dialogs.Info("Enter available empty slot numbers, separated by commas.", "Draft turn");
            return;
        }
        Draft.Turn = DraftTurn.Start(phase, team, slots, Seconds);
        Changed();
    }

    private void Advance()
    {
        foreach (var step in DraftTurn.Sequence(Draft.BansPerTeam))
        {
            var team = step.Blue == _match.State.BlueIsTeam1 ? 1 : 2;
            var slots = step.Slots.Where(slot => Heroes(step.Phase, team)[slot - 1] == null).ToArray();
            if (slots.Length == 0) continue;
            Draft.Turn = DraftTurn.Start(step.Phase, team, slots, Seconds);
            return;
        }
        Draft.Turn = new DraftTurn { Phase = "complete" };
    }

    [RelayCommand]
    private void SuggestedTurn()
    {
        if (!InDraft()) return;
        Advance();
        Changed();
    }

    [RelayCommand]
    private void EndDraft()
    {
        Draft.Turn = new DraftTurn { Phase = "complete" };
        Changed();
    }

    [RelayCommand]
    private void PauseResume()
    {
        Draft.Turn.ToggleClock();
        Changed();
    }

    [RelayCommand]
    private void SetClock()
    {
        if (!Draft.Turn.IsActive) return;
        Draft.Turn.DurationMs = Seconds * 1000;
        Draft.Turn.RemainingMs = Draft.Turn.DurationMs;
        if (Draft.Turn.EndMs.HasValue)
            Draft.Turn.EndMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Draft.Turn.DurationMs;
        Changed();
    }

    public HeroSelectionViewModel(MatchStateService match, HeroService heroes,
                                  DialogService dialogs, OverlayDirector director)
    {
        _match = match;
        _heroes = heroes;
        _dialogs = dialogs;
        _director = director;

        var state = _match.State;
        var draft = state.Draft;
        _bansPerTeam = Math.Clamp(draft.BansPerTeam, 0, DraftState.MaxBans);

        Team1 = new TeamDraftViewModel(state.Team1.Name, state.BlueIsTeam1 ? "Blue · First pick" : "Red", state.Team1,
                                       draft.Picks1, draft.Bans1, OnPick, OnClear);
        Team2 = new TeamDraftViewModel(state.Team2.Name, state.BlueIsTeam1 ? "Red" : "Blue · First pick", state.Team2,
                                       draft.Picks2, draft.Bans2, OnPick, OnClear);
        Team1.RebuildBans(_bansPerTeam);
        Team2.RebuildBans(_bansPerTeam);
    }

    // The "bans per team" box changed
    partial void OnBansPerTeamChanged(int value)
    {
        var draft = _match.State.Draft;
        draft.BansPerTeam = value;
        draft.LastEdit = null;

        // Bans that no longer exist are removed
        for (var i = value; i < DraftState.MaxBans; i++)
        {
            draft.Bans1[i] = null;
            draft.Bans2[i] = null;
        }

        draft.Turn.Normalize(value);
        Team1.RebuildBans(value);
        Team2.RebuildBans(value);
        Changed();
    }

    private void OnPick(DraftSlotViewModel slot)
    {
        var used = Team1.AllSlots.Concat(Team2.AllSlots)
            .Where(other => other != slot && other.Picked != null).Select(other => other.Picked!.Id);
        var hero = _dialogs.ShowHeroPicker(new HeroPickerViewModel(_heroes, used));
        if (hero == null) return;

        var usedBy = FindUsage(hero.Id, slot);
        if (usedBy != null)
        {
            _dialogs.Info($"{hero.Name} is already {usedBy}.", "Hero not available");
            return;
        }

        var turn = Draft.Turn;
        var team = Team1.AllSlots.Contains(slot) ? 1 : 2;
        var previous = slot.Picked;
        slot.SetHero(HeroSnapshot.From(hero));
        var kind = slot.IsBan ? "Ban" : "Pick";
        _match.Record(previous == null ? $"{kind} · {hero.Name}" : $"{kind} corrected · {previous.Name} → {hero.Name}");
        if (turn.Team == team && turn.Phase == (slot.IsBan ? "ban" : "pick") &&
            turn.Slots.Contains(slot.Index + 1) && turn.Slots.All(n => Heroes(turn.Phase, team)[n - 1] != null))
        {
            if (AutoAdvance) Advance();
            else Draft.Turn = new DraftTurn();
        }
        var turnChanged = !ReferenceEquals(turn, Draft.Turn);
        Draft.LastEdit = new(team, slot.IsBan, slot.Index, previous, turnChanged ? turn : null, turnChanged ? Draft.Turn.Copy() : null);
        Changed();
    }

    private void OnClear(DraftSlotViewModel slot)
    {
        if (slot.Picked == null) return;
        Draft.LastEdit = new(Team1.AllSlots.Contains(slot) ? 1 : 2, slot.IsBan, slot.Index, slot.Picked, null, null);
        _match.Record($"Cleared {(slot.IsBan ? "ban" : "pick")} · {slot.Picked.Name}");
        slot.SetHero(null);
        Changed();
    }

    public bool CanUndoDraftEdit => Draft.LastEdit != null;

    [RelayCommand]
    private void UndoDraftEdit()
    {
        if (Draft.LastEdit is not { } edit) return;
        var team = edit.Team == 1 ? Team1 : Team2;
        var slot = team.AllSlots.FirstOrDefault(slot => slot.IsBan == edit.IsBan && slot.Index == edit.Slot);
        if (slot == null) return;
        if (edit.Before != null && FindUsage(edit.Before.Id, slot) is { } used)
        {
            _dialogs.Info($"{edit.Before.Name} is already {used}.");
            return;
        }
        slot.SetHero(edit.Before);
        if (_match.State.CurrentState == GameState.DraftPick && edit.PreviousTurn is { } previous && edit.ResultingTurn is { } after &&
            after.Id == Draft.Turn.Id && after.Phase == Draft.Turn.Phase && after.EndMs == Draft.Turn.EndMs)
            Draft.Turn = previous;
        Draft.LastEdit = null;
        _match.Record($"Undid {(edit.IsBan ? "ban" : "pick")} edit · slot {edit.Slot + 1}");
        Changed();
    }

    // A hero can only be picked or banned once per game
    private string? FindUsage(int heroId, DraftSlotViewModel except)
    {
        foreach (var (team, label) in new[] { (Team1, "TEAM 1"), (Team2, "TEAM 2") })
        {
            foreach (var slot in team.Picks)
                if (!ReferenceEquals(slot, except) && slot.Picked?.Id == heroId)
                    return $"picked by {label} ({slot.Ign})";

            foreach (var slot in team.Bans)
                if (!ReferenceEquals(slot, except) && slot.Picked?.Id == heroId)
                    return $"banned by {label}";
        }
        return null;
    }

    [RelayCommand]
    private void ResetDraft()
    {
        if (!_dialogs.Confirm("Clear all picks and bans?")) return;

        Draft.Turn = new DraftTurn();
        Draft.LastEdit = null;
        foreach (var slot in Team1.AllSlots.Concat(Team2.AllSlots).ToList())
            slot.SetHero(null);
        Changed();
    }

    // Tell whatever is on screen that the data changed
    internal void RefreshTurn() => OnPropertyChanged(nameof(TurnStatus));

    private void Changed()
    {
        RefreshTurn();
        OnPropertyChanged(nameof(CanUndoDraftEdit));
        _ = _director.UpdateDataAsync();
    }
}