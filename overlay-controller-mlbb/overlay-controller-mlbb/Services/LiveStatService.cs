using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Threading;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

internal readonly record struct LiveStatKey(int Team, string Metric, int Slot = 0)
{
    public static IEnumerable<LiveStatKey> All
    {
        get
        {
            for (var team = 1; team <= 2; team++)
            {
                yield return new(team, "gold");
                yield return new(team, "towers");
                for (var slot = 1; slot <= 5; slot++) yield return new(team, "kda", slot);
            }
        }
    }

    public string Binding(string side) => Slot == 0 ? $"live.{side}.{Metric}" : $"live.{side}.slot{Slot}.{Metric}";
}

internal sealed record LiveStatReading(string Value, DateTimeOffset At, string? TowerMode = null, bool Held = false);

internal sealed record ObserverGame(MatchState Match, int Number, string Roster, bool BlueIsTeam1, bool Rehearsal)
{
    public int TeamForSide(string side) => (side.Equals("Blue", StringComparison.OrdinalIgnoreCase) == BlueIsTeam1) ? 1 : 2;
    public static ObserverGame Capture(MatchState state, bool rehearsal) => new(state, state.GameNumber,
        JsonSerializer.Serialize(new[] { state.Team1, state.Team2 }.Select(team => new
        {
            team.Name,
            Players = team.Players.Take(5)
        })), state.BlueIsTeam1, rehearsal);
}

/// <summary>Verified values for the current games, indexed by team rather than by HUD side.</summary>
public sealed class LiveStatService
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(20);
    private readonly MatchStateService _match;
    private readonly WebServerHost _server;
    private readonly object _gate = new();
    private readonly ConditionalWeakTable<MatchState, GameReadings> _games = new();
    private readonly Output _program = new();
    private readonly Output _rehearsal = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private long _version;

    private sealed class GameReadings
    {
        public int Number { get; set; }
        public string Roster { get; set; } = "";
        public Dictionary<LiveStatKey, LiveStatReading> Values { get; } = new();
    }

    private sealed class Output
    {
        public LiveStatsMessage? Latest { get; set; }
        public long SentVersion { get; set; }
    }

    public LiveStatService(MatchStateService match, WebServerHost server)
    {
        _match = match;
        _server = server;
        _timer.Tick += async (_, _) => await PublishAsync();
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    internal ObserverGame CurrentGame => ObserverGame.Capture(_match.State, _match.IsRehearsal);

    private GameReadings Readings(ObserverGame game)
    {
        var readings = _games.GetOrCreateValue(game.Match);
        if (readings.Number != game.Number || readings.Roster != game.Roster)
        {
            readings.Number = game.Number;
            readings.Roster = game.Roster;
            readings.Values.Clear();
        }
        return readings;
    }

    internal LiveStatReading? LastAccepted(ObserverGame game, LiveStatKey key)
    {
        lock (_gate) return game == CurrentGame ? Readings(game).Values.GetValueOrDefault(key) : null;
    }

    internal bool Accept(ObserverGame game, IReadOnlyDictionary<LiveStatKey, LiveStatReading> entries)
    {
        lock (_gate)
        {
            if (game != CurrentGame || entries.Count == 0) return false;
            var stored = Readings(game).Values;
            // Accept the whole group or leave it untouched. An older scan cannot undo a later correction.
            if (entries.Any(entry => stored.TryGetValue(entry.Key, out var prior) && prior.At >= entry.Value.At))
                return false;
            foreach (var entry in entries) stored[entry.Key] = entry.Value;
            return true;
        }
    }

    internal void Hold(ObserverGame game, IEnumerable<LiveStatKey> keys, DateTimeOffset observedAt)
    {
        lock (_gate)
        {
            if (game != CurrentGame) return;
            var values = Readings(game).Values;
            foreach (var key in keys)
                if (values.TryGetValue(key, out var reading) && reading.At <= observedAt)
                    values[key] = reading with { Held = true };
        }
    }

    internal static string Status(LiveStatReading? reading, DateTimeOffset now) =>
        reading == null ? "Unknown" : reading.Held || now - reading.At >= FreshFor ? "Stale" : "Verified";

    internal static void AddSample(Dictionary<string, string> data)
    {
        foreach (var side in new[] { "blue", "red" })
        {
            var isBlue = side == "blue";
            var at = DateTimeOffset.UtcNow;
            Add(data, new(1, "gold"), side, new(isBlue ? "36.4k" : "33.7k", at), at);
            Add(data, new(1, "towers"), side, new(isBlue ? "4" : "2", at, "Destroyed"), at);
            for (var slot = 1; slot <= 5; slot++)
                Add(data, new(1, "kda", slot), side, new($"{slot + 4}/{slot + 1}/{slot + 6}", at), at);
        }
    }

    private static void Add(Dictionary<string, string> data, LiveStatKey key, string side,
        LiveStatReading? reading, DateTimeOffset now)
    {
        var name = key.Binding(side);
        data[name] = reading?.Value ?? "—";
        data[name + ".status"] = Status(reading, now);
        data[name + ".updatedAt"] = reading?.At.ToUniversalTime().ToString("O") ?? "";
        if (key.Metric == "towers") data[$"live.{side}.towersMode"] = reading?.TowerMode ?? "";
        if (key.Metric != "kda") return;
        var parts = reading?.Value.Split('/');
        var prefix = $"live.{side}.slot{key.Slot}";
        data[prefix + ".kills"] = parts?[0] ?? "—";
        data[prefix + ".deaths"] = parts?[1] ?? "—";
        data[prefix + ".assists"] = parts?[2] ?? "—";
    }

    public LiveStatsMessage Snapshot(bool rehearsal)
    {
        lock (_gate)
        {
            var state = _match.StateForOutput(rehearsal);
            var data = new Dictionary<string, string>();
            var game = state == null ? null : ObserverGame.Capture(state, rehearsal);
            var values = game == null ? null : Readings(game).Values;
            var blueIsTeam1 = game?.BlueIsTeam1 ?? true;
            var now = DateTimeOffset.UtcNow;
            foreach (var key in LiveStatKey.All)
                Add(data, key, blueIsTeam1 == (key.Team == 1) ? "blue" : "red", values?.GetValueOrDefault(key), now);
            var output = rehearsal ? _rehearsal : _program;
            if (output.Latest is not { } last || data.Any(pair => last.Data.GetValueOrDefault(pair.Key) != pair.Value))
                output.Latest = new(++_version, data);
            return output.Latest;
        }
    }

    public Task PublishAsync() => Task.WhenAll(PublishAsync(false), PublishAsync(true));

    private async Task PublishAsync(bool rehearsal)
    {
        LiveStatsMessage message;
        var output = rehearsal ? _rehearsal : _program;
        lock (_gate)
        {
            message = Snapshot(rehearsal);
            if (!_server.IsRunning || output.SentVersion >= message.Version) return;
            output.SentVersion = message.Version;
        }
        try { await _server.SendAsync("LiveStats", message, rehearsal); }
        catch
        {
            lock (_gate)
                if (output.SentVersion == message.Version) output.SentVersion = 0;
        }
    }
}
