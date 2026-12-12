using System.IO;
using System.Text.Json;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

public sealed class BroadcastChecks(WebServerHost server, OverlayService overlays, HeroService heroes)
{
    public IReadOnlyList<string> ForMatch(MatchState state)
    {
        var findings = new List<string>();
        if (!server.IsRunning) findings.Add("The overlay server is offline. Open Connections.");
        if (!server.Clients.HasSources) findings.Add("No named OBS browser source is connected. Copy the URL from Connections into OBS.");
        var library = overlays.GetAll();
        var designs = library.ToDictionary(design => design.Key, design => design.DesignJson, StringComparer.OrdinalIgnoreCase);
        var missing = OverlayCatalog.All.Where(item => !HasGraphic(item.Key, designs.GetValueOrDefault(item.Key)))
            .Select(item => item.Label.Replace(" (stays)", "")).ToArray();
        if (missing.Length > 0) findings.Add("Graphics unavailable: " + string.Join(", ", missing));
        for (var team = 1; team <= 2; team++)
        {
            var snapshot = state.TeamOf(team);
            var name = string.IsNullOrWhiteSpace(snapshot.Name) ? $"Team {team}" : snapshot.Name;
            if (string.IsNullOrWhiteSpace(snapshot.Name) || snapshot.Players.Take(5).Any(string.IsNullOrWhiteSpace))
                findings.Add($"{name}: fill in the team name and all five player names.");
            if (!Exists(AppPaths.LogoImages, snapshot.LogoFile)) findings.Add($"{name}: add a logo.");
        }

        var roster = heroes.GetAll();
        var missingArt = roster.Count(hero => !Exists(AppPaths.HeroImages, hero.IconFile) || !Exists(AppPaths.HeroImages, hero.SplashFile));
        if (roster.Count == 0) findings.Add("Import the hero library before drafting.");
        else if (missingArt > 0) findings.Add($"{missingArt} hero(es) need an icon or splash in Heroes.");
        findings.AddRange(ForDesigns(library));
        return findings;
    }

    public static bool HasGraphic(string key, string? json)
    {
        if (json == null) return OverlayService.HasHandcodedFile(key);
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.TryGetProperty("elements", out var elements) &&
                   elements.ValueKind == JsonValueKind.Array && elements.GetArrayLength() > 0;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return false; }
    }

    public static IReadOnlyList<string> ForDesigns(IEnumerable<OverlayDefinition> designs)
    {
        var findings = new List<string>();
        var advancedDraft = false;
        foreach (var design in designs)
        {
            try
            {
                using var document = JsonDocument.Parse(design.DesignJson);
                var elements = document.RootElement.GetProperty("elements").EnumerateArray().ToArray();
                if (elements.Length == 0) findings.Add($"{design.DisplayName}: empty canvas.");
                var outside = elements.Count(element =>
                {
                    var x = Number(element, "x", 0);
                    var y = Number(element, "y", 0);
                    return x < 0 || y < 0 || x + Number(element, "w", 100) > 1920 || y + Number(element, "h", 100) > 1080;
                });
                if (outside > 0) findings.Add($"{design.DisplayName}: {outside} element(s) cross the canvas edge. Check intentional bleed in Preview.");
                advancedDraft |= elements.Any(element => StringValue(element, "type") is "progress" or "arrow" ||
                    StringValue(element, "timerSource") == "draft" ||
                    element.TryGetProperty("trigger", out var trigger) && trigger.ValueKind == JsonValueKind.Object &&
                    StringValue(trigger, "phase") is "draft" or "ban" or "pick" or "pickSelected");
                foreach (var asset in OverlayService.AssetNames(design.DesignJson).Distinct(StringComparer.OrdinalIgnoreCase))
                    if (!Exists(AppPaths.OverlayAssets, asset)) findings.Add($"{design.DisplayName}: missing media {asset}.");
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                findings.Add($"{design.DisplayName}: design could not be read.");
            }
        }

        if (advancedDraft) findings.Add("Draft-driven elements require a Client build with draft timers and triggers. Distribute the matching Client.");
        return findings;
    }

    private static string? StringValue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double Number(JsonElement element, string name, double fallback) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : fallback;

    private static bool Exists(string folder, string? name) =>
        !string.IsNullOrWhiteSpace(name) && name == Path.GetFileName(name) && File.Exists(Path.Combine(folder, name));
}
