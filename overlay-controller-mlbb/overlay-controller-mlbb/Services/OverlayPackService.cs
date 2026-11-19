using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

public record PackOverlayInfo(string Key, string Name, bool Exists);
public record PackInfo(List<PackOverlayInfo> Overlays);
public record PackExportResult(int Overlays, int Assets, int HeroArtElements);
public record PackImportResult(int Imported, int Skipped, int Assets);

/// <summary>
/// Exports and imports overlay designs as one file (.mlbbpack, a ZIP):
/// pack.json with the designs, and assets/ with the images and videos they use.
/// Hero pictures are never included (they belong to your own Database).
/// </summary>
public class OverlayPackService
{
    private const string FormatName = "mlbb-overlay-pack";

    private static readonly Regex KeyPattern = new(@"^[a-z0-9][a-z0-9._-]*$");
    private static readonly string[] AssetExtensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg", ".webm"];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public class PackEntry
    {
        public string? Key { get; set; }
        public string? Name { get; set; }
        public string? Layer { get; set; }
        public string? DesignJson { get; set; }
    }

    public class PackFile
    {
        public string? Format { get; set; }
        public int Version { get; set; }
        public List<PackEntry> Overlays { get; set; } = new();
    }

    private readonly OverlayService _overlays;

    public OverlayPackService(OverlayService overlays)
    {
        _overlays = overlays;
    }

    // ---------- Export ----------

    public PackExportResult Export(string path)
    {
        var definitions = _overlays.GetAll();

        // Find the images and videos used by the designs
        var assetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var heroArt = 0;
        foreach (var definition in definitions)
        {
            foreach (Match match in Regex.Matches(definition.DesignJson, @"/media/assets/([^""\\]+)"))
                assetNames.Add(Path.GetFileName(Uri.UnescapeDataString(match.Groups[1].Value)));

            heroArt += Regex.Matches(definition.DesignJson, "/media/heroes/").Count;
        }

        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        var pack = new PackFile
        {
            Format = FormatName,
            Version = 1,
            Overlays = definitions.Select(d => new PackEntry
            {
                Key = d.Key,
                Name = d.DisplayName,
                Layer = d.Layer,
                DesignJson = d.DesignJson
            }).ToList()
        };

        var entry = zip.CreateEntry("pack.json");
        using (var stream = entry.Open())
        {
            JsonSerializer.Serialize(stream, pack, Json);
        }

        var written = 0;
        foreach (var name in assetNames)
        {
            var source = Path.Combine(AppPaths.OverlayAssets, name);
            if (!File.Exists(source)) continue;

            zip.CreateEntryFromFile(source, "assets/" + name);
            written++;
        }

        return new PackExportResult(definitions.Count, written, heroArt);
    }

    // ---------- Import ----------

    private static PackFile ReadPack(ZipArchive zip)
    {
        var entry = zip.GetEntry("pack.json")
                    ?? throw new InvalidDataException("This is not an overlay pack (pack.json is missing).");

        using var stream = entry.Open();
        var pack = JsonSerializer.Deserialize<PackFile>(stream, Json);
        if (pack == null || pack.Format != FormatName)
            throw new InvalidDataException("This file is not an overlay pack made by this app.");

        return pack;
    }

    /// <summary>Looks inside a pack without importing anything.</summary>
    public PackInfo Inspect(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var pack = ReadPack(zip);
        var existing = _overlays.GetAll().Select(o => o.Key).ToHashSet();

        var list = pack.Overlays
            .Where(o => !string.IsNullOrWhiteSpace(o.Key))
            .Select(o => new PackOverlayInfo(o.Key!, string.IsNullOrWhiteSpace(o.Name) ? o.Key! : o.Name!, existing.Contains(o.Key!)))
            .ToList();

        return new PackInfo(list);
    }

    /// <summary>overwrite = replace designs that already exist (otherwise they are skipped).</summary>
    public PackImportResult Import(string path, bool overwrite)
    {
        using var zip = ZipFile.OpenRead(path);
        var pack = ReadPack(zip);
        var existing = _overlays.GetAll().Select(o => o.Key).ToHashSet();

        var imported = 0;
        var skipped = 0;
        foreach (var overlay in pack.Overlays)
        {
            if (overlay.Key == null || !KeyPattern.IsMatch(overlay.Key) || string.IsNullOrWhiteSpace(overlay.DesignJson))
            {
                skipped++;
                continue;
            }
            if (existing.Contains(overlay.Key) && !overwrite)
            {
                skipped++;
                continue;
            }

            var layer = overlay.Layer == OverlayLayers.Base ? OverlayLayers.Base : OverlayLayers.Event;
            var name = string.IsNullOrWhiteSpace(overlay.Name) ? overlay.Key : overlay.Name;
            _overlays.Save(overlay.Key, name, layer, overlay.DesignJson);
            imported++;
        }

        // Images and videos: never overwrite a file you already have
        var assets = 0;
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(entry.Name))
                continue;

            var fileName = Path.GetFileName(entry.Name);
            if (fileName.Length == 0 || !AssetExtensions.Contains(Path.GetExtension(fileName).ToLowerInvariant()))
                continue;

            var target = Path.Combine(AppPaths.OverlayAssets, fileName);
            if (File.Exists(target)) continue;

            entry.ExtractToFile(target);
            assets++;
        }

        return new PackImportResult(imported, skipped, assets);
    }
}