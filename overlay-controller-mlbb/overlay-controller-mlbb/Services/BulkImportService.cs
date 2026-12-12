using MlbbOverlay.Data;
using MlbbOverlay.Models;
using System.IO;

namespace MlbbOverlay.Services;

public class BulkImportResult
{
    public int Created { get; set; }
    public int Updated { get; set; }
    public List<string> Skipped { get; } = new();
}

/// <summary>
/// Imports a folder of images named like Layla_icon.png, Layla_splash.png, Layla_full.png.
/// Only the LAST underscore separates the name from the type (icon / splash / full),
/// so names like "Yi_Sun-shin_icon.png" work too.
/// </summary>
public class BulkImportService
{
    private static readonly string[] Kinds = ["icon", "splash", "full"];
    private class Group
    {
        public string DisplayName = "";
        public Dictionary<string, string> Files = new();
    }

    // "Chang'e", "Chang_e" and "chang e" all become "change", so they match the same hero.
    private static string Normalize(string s) =>
        new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    public BulkImportResult Import(string folder)
    {
        var result = new BulkImportResult();
        var groups = new Dictionary<string, Group>();

        // 1) Read the file names and group them by hero
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            if (!ImageStore.IsImage(file)) continue;

            var fileName = Path.GetFileName(file);
            var stem = Path.GetFileNameWithoutExtension(file);
            var cut = stem.LastIndexOf('_');
            if (cut <= 0) { result.Skipped.Add(fileName); continue; }

            var namePart = stem[..cut];
            var kind = stem[(cut + 1)..].ToLowerInvariant();
            if (kind == "fullbody") kind = "full";
            if (!Kinds.Contains(kind)) { result.Skipped.Add(fileName); continue; }

            var key = Normalize(namePart);
            if (key.Length == 0) { result.Skipped.Add(fileName); continue; }

            if (!groups.TryGetValue(key, out var group))
            {
                group = new Group { DisplayName = namePart.Replace('_', ' ').Trim() };
                groups[key] = group;
            }
            group.Files[kind] = file;
        }

        // 2) Create or update the heroes
        using var db = new AppDbContext();
        using var artwork = new HeroArtworkBatch();
        var existing = db.Heroes.AsEnumerable().GroupBy(h => Normalize(h.Name))
            .ToDictionary(group => group.Key, group => group.First());

        foreach (var (key, group) in groups)
        {
            existing.TryGetValue(key, out var hero);
            var isNew = hero == null;

            if (hero == null)
            {
                hero = new Hero { Name = group.DisplayName, Role = HeroRole.Unassigned };
                db.Heroes.Add(hero);
            }

            foreach (var (kind, file) in group.Files)
            {
                var change = new ImageChange(file, false);
                switch (kind)
                {
                    case "icon": hero.IconFile = artwork.Apply(hero.IconFile, change, hero.Name, kind); break;
                    case "splash": hero.SplashFile = artwork.Apply(hero.SplashFile, change, hero.Name, kind); break;
                    case "full": hero.FullBodyFile = artwork.Apply(hero.FullBodyFile, change, hero.Name, kind); break;
                }
            }

            if (isNew) result.Created++; else result.Updated++;
        }

        artwork.Commit(db);
        return result;
    }
}
