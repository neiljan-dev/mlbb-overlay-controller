using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MlbbOverlay.Services;

internal enum TowerCounter { Destroyed, Remaining }

internal sealed record HudCrop(int X, int Y, int Width, int Height)
{
    public bool IsValid => X >= 0 && Y >= 0 && Width >= 4 && Height >= 4 &&
        (long)X + Width <= ObserverLayout.Width && (long)Y + Height <= ObserverLayout.Height;
}

internal sealed class ObserverLayout
{
    public const int Width = 1280;
    public const int Height = 720;
    public const string Live = "Live HUD marker";
    public const string Replay = "Replay marker";
    public const string Scoreboard = "Scoreboard marker";
    public static string Gold(string side) => $"{side} gold";
    public static string Towers(string side) => $"{side} towers";
    public static string Row(string side, int row) => $"{side} row {row}";
    public static readonly string[] Sides = ["Blue", "Red"];
    public static IEnumerable<string> Counters => Sides.SelectMany(side => new[] { Gold(side), Towers(side) });
    public static IEnumerable<string> Rows => Sides.SelectMany(side => Enumerable.Range(1, 5).Select(row => Row(side, row)));
    public static IEnumerable<string> Regions => new[] { Live, Replay, Scoreboard }.Concat(Counters).Concat(Rows);

    public string Tesseract { get; set; } = "tesseract";
    public string Ffmpeg { get; set; } = "ffmpeg";
    public string Device { get; set; } = "";
    public string LiveText { get; set; } = "LIVE HUD";
    public string ReplayText { get; set; } = "REPLAY";
    public string ScoreboardText { get; set; } = "SCOREBOARD";
    public TowerCounter TowerMode { get; set; }
    public int MaxTowers { get; set; } = 9;
    public Dictionary<string, HudCrop> Crops { get; set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true,
        Converters = { new JsonStringEnumConverter() } };
    private static string PathToProfile => Path.Combine(AppPaths.Root, "observer-layout.json");

    public static ObserverLayout Load() => File.Exists(PathToProfile)
        ? Parse(File.ReadAllText(PathToProfile)) : Synthetic();

    public void Save()
    {
        var json = JsonSerializer.Serialize(this, Json);
        Parse(json);
        var temporary = PathToProfile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, PathToProfile, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static ObserverLayout Parse(string json)
    {
        var profile = JsonSerializer.Deserialize<ObserverLayout>(json, Json) ??
            throw new InvalidDataException("The saved layout is empty.");
        if (profile.Crops == null || profile.Crops.Values.Any(crop => crop?.IsValid != true))
            throw new InvalidDataException("The saved layout contains an invalid crop.");
        return profile;
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Tesseract))
            throw new InvalidOperationException("Choose a Tesseract 5 executable.");
        if (string.IsNullOrWhiteSpace(LiveText) || string.IsNullOrWhiteSpace(ReplayText) ||
            string.IsNullOrWhiteSpace(ScoreboardText) ||
            string.Equals(LiveText.Trim(), ReplayText.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Set distinct live and replay marker text and set the scoreboard marker text.");
        if (MaxTowers is < 1 or > 30 || !Enum.IsDefined(TowerMode))
            throw new InvalidOperationException("Choose a tower mode and a maximum of 1 to 30.");
        var missing = Regions.FirstOrDefault(region => !Crops.TryGetValue(region, out var crop) || !crop.IsValid);
        if (missing != null) throw new InvalidOperationException($"Draw the crop for {missing}.");
    }

    public static ObserverLayout Synthetic()
    {
        var profile = new ObserverLayout();
        profile.Crops[Live] = new(498, 20, 284, 53);
        profile.Crops[Replay] = profile.Crops[Live];
        profile.Crops[Scoreboard] = new(470, 215, 340, 60);
        foreach (var (side, x) in new[] { ("Blue", 98), ("Red", 991) })
        {
            profile.Crops[Gold(side)] = new(x, 73, 190, 64);
            profile.Crops[Towers(side)] = new(x, 148, 190, 58);
            for (var row = 1; row <= 5; row++) profile.Crops[Row(side, row)] = new(x, 293 + 65 * (row - 1), 190, 56);
        }
        return profile;
    }
}
