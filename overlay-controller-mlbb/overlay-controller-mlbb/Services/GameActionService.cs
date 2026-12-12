using CommunityToolkit.Mvvm.Messaging;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

/// <summary>
/// What every Game State button does: which overlay to show and with which data.
/// teamIndex is 1 or 2 (Team 1 or Team 2), playerIndex is 0 to 4.
/// </summary>
public class GameActionService
{
    private readonly MatchStateService _match;
    private readonly OverlayDirector _director;

    public GameActionService(MatchStateService match, OverlayDirector director)
    {
        _match = match;
        _director = director;
    }

    private MatchState State => _match.State;

    // ---------- State switch ----------

    private static string? BaseKeyFor(GameState state) => state switch
    {
        GameState.DraftPick => "draftpick.ov",
        GameState.Ingame => "ingame.ov",
        _ => null            // Postgame and Neiljan show something only after you press a button
    };

    public async Task SetStateAsync(GameState state)
    {
        if (State.CurrentState == GameState.DraftPick && state != GameState.DraftPick)
            State.Draft.Turn = new DraftTurn();
        State.CurrentState = state;
        await _director.ClearAllAsync();

        var key = BaseKeyFor(state);
        if (key != null) await _director.ShowBaseAsync(key);
    }

    /// <summary>Called when the Controller opens: make sure the overlay of the current state is on screen.</summary>
    public async Task EnsureStateOverlayAsync()
    {
        var key = BaseKeyFor(State.CurrentState);
        if (key != null && _director.GetSnapshot().Base?.Key != key)
            await _director.ShowBaseAsync(key);
    }

    // ---------- Panic, undo, restore ----------

    public Task PanicAsync() => _director.HideAllAsync();

    public Task CancelLastAsync() => _director.CancelLastAsync();

    public Task RestoreAsync() => _director.RestoreAsync();

    // ---------- Ingame (event layer, goes through the queue) ----------

    public Task TurtleSlainAsync(int teamIndex, int playerIndex) => PlayerEventAsync("turtle", teamIndex, playerIndex);

    public Task LordSlainAsync(int teamIndex, int playerIndex) => PlayerEventAsync("lord", teamIndex, playerIndex);

    private async Task PlayerEventAsync(string kind, int teamIndex, int playerIndex, int count = 0, string? replaceId = null)
    {
        var key = kind == "kill" ? $"kill.{count}" : $"{State.OverlayNumberOf(teamIndex)}.{kind}";
        var extra = PlaceholderBuilder.PlayerData(State, "event.player", teamIndex, playerIndex);
        if (kind == "kill")
        {
            extra["event.kill.count"] = count.ToString();
            extra["event.kill.label"] = count switch
            {
                2 => "DOUBLE KILL",
                3 => "TRIPLE KILL",
                4 => "MANIAC",
                _ => "SAVAGE"
            };
        }

        var id = await _director.ShowEventAsync(key, extra, replaceId: replaceId);
        State.LastPlayerEvent = new(id, kind, count, teamIndex, playerIndex);
        if (replaceId != null)
        {
            _match.Record($"Corrected {kind} player · {extra["event.player.ign"]}");
            WeakReferenceMessenger.Default.Send(new MatchChangedMessage());
        }
    }

    public Task CorrectPlayerEventAsync(int teamIndex, int playerIndex) =>
        State.LastPlayerEvent is { } cue && (cue.Team != teamIndex || cue.Player != playerIndex)
            ? PlayerEventAsync(cue.Kind, teamIndex, playerIndex, cue.Count, cue.Id)
            : Task.CompletedTask;

    public Task TurtleSpawnAsync() => _director.ShowEventAsync("turtle.spawn");

    public Task LordSpawnAsync() => _director.ShowEventAsync("lord.spawn");

    public Task KillAsync(int teamIndex, int playerIndex, int count) => PlayerEventAsync("kill", teamIndex, playerIndex, count);

    public async Task VictoryAsync(int teamIndex)
    {
        if (State.AutoSeriesPoint) await SetGameWinnerAsync(teamIndex);
        await _director.ShowEventAsync($"{State.OverlayNumberOf(teamIndex)}.win");
    }

    public async Task SetGameWinnerAsync(int? teamIndex)
    {
        if (State.CurrentGameWinner == teamIndex) return;
        if ((teamIndex == 1 && State.SeriesScore1 >= State.GamesToWin) ||
            (teamIndex == 2 && State.SeriesScore2 >= State.GamesToWin))
            throw new InvalidOperationException("This team already has enough points to win the series. Check the series score.");
        if (State.CurrentGameWinner == 1) State.SeriesScore1 = Math.Max(0, State.SeriesScore1 - 1);
        if (State.CurrentGameWinner == 2) State.SeriesScore2 = Math.Max(0, State.SeriesScore2 - 1);
        State.CurrentGameWinner = teamIndex;
        if (teamIndex == 1) State.SeriesScore1++;
        if (teamIndex == 2) State.SeriesScore2++;
        _match.Record(teamIndex is int winner ? $"Game {State.GameNumber} winner · {State.TeamOf(winner).Name}" : $"Cleared game {State.GameNumber} winner");
        CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default.Send(new MatchChangedMessage());
        await _director.UpdateDataAsync();
    }

    public async Task StartNextGameAsync()
    {
        State.GameNumber++;
        State.CurrentGameWinner = null;
        State.LastPlayerEvent = null;
        State.BlueIsTeam1 = !State.BlueIsTeam1;
        State.Draft.ClearHeroes();
        State.StatusScore1 = State.StatusScore2 = 0;
        _match.Record($"Started game {State.GameNumber}");
        await SetStateAsync(GameState.DraftPick);
    }


    // ---------- Postgame (base layer, stays until you switch) ----------

    public Task ResultAsync(int teamIndex, bool stage = false)
    {
        var extra = PlaceholderBuilder.TeamData(State, "result", teamIndex);
        return CueAsync("result.ov", stage, () => extra);
    }

    public Task MvpAsync(int teamIndex, int playerIndex, bool stage = false)
    {
        var extra = PlaceholderBuilder.PlayerData(State, "mvp.player", teamIndex, playerIndex);
        return CueAsync("mvp.ov", stage, () => extra);
    }

    public Task StatusAsync(int scoreTeam1, int scoreTeam2)
    {
        State.StatusScore1 = scoreTeam1;
        State.StatusScore2 = scoreTeam2;
        _match.Record($"Updated status score · {scoreTeam1}–{scoreTeam2}");
        return _director.ShowBaseAsync("status.ov", undoable: true);
    }

    // ---------- Neiljan / ads (base layer, stays until you switch) ----------

    /// <summary>ad1 or ad2 with a countdown. The overlay page counts down to an end time.</summary>
    public Task AdAsync(int adNumber, int minutes, bool stage = false)
    {
        return CueAsync($"ad{adNumber}", stage, () => new()
        {
            ["timer.end"] = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeMilliseconds().ToString(),
            ["timer.minutes"] = minutes.ToString()
        });
    }

    /// <summary>ad3: looping ads, no timer.</summary>
    public Task Ad3Async(bool stage = false) => CueAsync("ad3", stage);

    private Task CueAsync(string key, bool stage, Func<Dictionary<string, string>?>? extra = null)
    {
        if (!stage) return _director.ShowBaseAsync(key, extra?.Invoke(), undoable: true);
        _director.Stage(key, extra);
        return Task.CompletedTask;
    }

    // ---------- Overlay Animation panel: play any overlay with a sample player ----------

    /// <summary>
    /// Plays or replays an overlay from the Overlay Animation list. It never changes the series score
    /// or the game state. Use test mode to fill it with dummy data.
    /// </summary>
    public Task PlayOverlayAsync(OverlayInfo info, bool stage = false)
    {
        var blue = State.BlueIsTeam1 ? 1 : 2;
        var red = 3 - blue;

        if (info.Key.StartsWith("kill.", StringComparison.Ordinal) &&
            int.TryParse(info.Key.AsSpan(5), out var count) && count is >= 2 and <= 5)
        {
            return KillAsync(count % 2 == 0 ? blue : red, 0, count);   // alternate sides to check the colors
        }

        return info.Key switch
        {
            "1.turtle" => TurtleSlainAsync(blue, 0),
            "2.turtle" => TurtleSlainAsync(red, 0),
            "1.lord" => LordSlainAsync(blue, 0),
            "2.lord" => LordSlainAsync(red, 0),
            "turtle.spawn" => TurtleSpawnAsync(),
            "lord.spawn" => LordSpawnAsync(),
            "1.win" or "2.win" => _director.ShowEventAsync(info.Key),
            "result.ov" => ResultAsync(blue),
            "mvp.ov" => MvpAsync(red, 0),
            "nextmatch.ov" => CueAsync(info.Key, stage, () => new()
            {
                ["next.match"] = State.NextFixture ?? "Northern Esports vs Southern Esports"
            }),
            "ad1" => AdAsync(1, 2),
            "ad2" => AdAsync(2, 2),
            "ad3" => Ad3Async(),
            _ => info.Layer == OverlayLayers.Base
                ? CueAsync(info.Key, stage)
                : _director.ShowEventAsync(info.Key)
        };
    }

}