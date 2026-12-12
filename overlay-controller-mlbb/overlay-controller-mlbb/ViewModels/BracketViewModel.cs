using CommunityToolkit.Mvvm.ComponentModel;
using MlbbOverlay.Models;
using MlbbOverlay.Services;

namespace MlbbOverlay.ViewModels;

public sealed class BracketViewModel(
    Navigator navigator, MatchStateService match, ProfileService profiles,
    DialogService dialogs, OverlayDirector director) : ObservableObject
{
    public object? CompletedSeries
    {
        get
        {
            var state = match.State;
            if (state.Fixture == null || Math.Max(state.SeriesScore1, state.SeriesScore2) != state.GamesToWin ||
                state.SeriesScore1 == state.SeriesScore2) return null;
            return new { fixture = state.Fixture, firstScore = state.SeriesScore1, secondScore = state.SeriesScore2 };
        }
    }

    public async Task OpenFixtureAsync(BracketFixture fixture, SeriesFormat format, string? next)
    {
        if (match.IsRehearsal || fixture.FirstId == fixture.SecondId ||
            string.IsNullOrWhiteSpace(fixture.First) || string.IsNullOrWhiteSpace(fixture.Second)) return;
        if (match.State.Fixture is { } current && current.BracketId == fixture.BracketId && current.Key == fixture.Key &&
            current.FirstId == fixture.FirstId && current.SecondId == fixture.SecondId)
        {
            if (match.State.GameNumber == 1 && match.State.SeriesScore1 == 0 && match.State.SeriesScore2 == 0)
                match.State.Format = format;
            match.State.NextFixture = next;
            navigator.Navigate<ControllerViewModel>().GameState.StartOutput();
            return;
        }
        if (match.State.HasRosterDraft() &&
            !dialogs.Confirm($"Open {fixture.First} vs {fixture.Second} and replace the current match setup?")) return;

        var profileIds = profiles.GetProfiles().Select(p => p.Id).OrderByDescending(id => id == match.State.ProfileId);
        var teams = profileIds.Select(id => (Id: id, Teams: profiles.GetTeams(id))).ToArray();
        var profile = teams.FirstOrDefault(p => p.Teams.Any(team => Same(team.Name, fixture.First)) &&
                                               p.Teams.Any(team => Same(team.Name, fixture.Second)));
        var profileId = profile.Teams != null ? profile.Id : match.State.ProfileId;
        var saved = profile.Teams ?? teams.FirstOrDefault(p => p.Id == profileId).Teams ?? [];
        TeamSnapshot Find(string name)
        {
            var otherMatches = teams.SelectMany(profile => profile.Teams).Where(team => Same(team.Name, name)).Take(2).ToArray();
            var team = saved.FirstOrDefault(item => Same(item.Name, name)) ?? (otherMatches.Length == 1 ? otherMatches[0] : null);
            if (team == null) return new() { Name = name };
            return new()
            {
                Name = name,
                LogoFile = team.LogoFile,
                Players = Enumerable.Range(1, 5).Select(order => team.Players.FirstOrDefault(p => p.Order == order)?.Ign ?? "").ToList()
            };
        }

        var state = new MatchState
        {
            ProfileId = profileId, Team1 = Find(fixture.First), Team2 = Find(fixture.Second),
            Format = format, Fixture = fixture, NextFixture = next
        };
        await director.ClearAllAsync();
        match.Replace(state);
        match.Record($"Opened bracket fixture · {fixture.First} vs {fixture.Second}");
        if (state.Team1.Players.Concat(state.Team2.Players).Any(string.IsNullOrWhiteSpace))
            navigator.Navigate<TeamSetupViewModel>();
        else navigator.Navigate<ControllerViewModel>().GameState.StartOutput();
    }

    public void RecordPublished(string bracketId, string key, string? next)
    {
        if (match.State.Fixture is not { } current || current.BracketId != bracketId || current.Key != key) return;
        match.State.NextFixture = next;
        match.Record($"Published bracket result · {match.State.SeriesScore1}–{match.State.SeriesScore2}");
    }

    private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
