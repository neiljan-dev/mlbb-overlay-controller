using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

/// <summary>Holds the live match. Everything else in the app reads and changes the match through this.</summary>
public class MatchStateService
{
    public MatchState State { get; private set; } = new();
    private MatchState? _live;
    public bool IsRehearsal => _live != null;
    public MatchState StateToSave => _live ?? State;
    internal MatchState? StateForOutput(bool rehearsal) => rehearsal ? (_live != null ? State : null) : StateToSave;

    public void StartRehearsal()
    {
        if (_live != null) return;
        _live = State;
        State = new MatchState
        {
            Format = _live.Format,
            ProfileId = _live.ProfileId,
            Team1 = new() { Name = "Rehearsal Blue", Players = ["Aster", "Finch", "Poppy", "Reed", "Sage"] },
            Team2 = new() { Name = "Rehearsal Red", Players = ["Ash", "Fern", "Iris", "Moss", "Wren"] }
        };
    }

    public void EndRehearsal()
    {
        if (_live == null) return;
        State = _live;
        _live = null;
    }

    public void Record(string text)
    {
        var log = State.BroadcastLog;
        log.Insert(0, new(DateTimeOffset.Now, text));
        if (log.Count > 80) log.RemoveRange(80, log.Count - 80);
    }


    public void ApplyTeamSetup(int? profileId, SeriesFormat format, TeamSnapshot team1, TeamSnapshot team2)
    {
        State.ProfileId = profileId;
        State.Format = format;
        State.Team1 = team1;
        State.Team2 = team2;
    }

    /// <summary>Used at startup to restore a saved match.</summary>
    public void Replace(MatchState state)
    {
        state.Normalize();
        State = state;
    }

    /// <summary>Starts a completely new match (keeps only the selected profile).</summary>
    public void Reset()
    {
        State = new MatchState { ProfileId = State.ProfileId };
    }
}
