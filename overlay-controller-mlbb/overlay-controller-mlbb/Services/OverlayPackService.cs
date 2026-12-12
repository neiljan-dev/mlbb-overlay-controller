using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using MlbbOverlay.Models;
using MlbbOverlay.Data;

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

#if !CLIENT
    public PackExportResult Export(string path)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            PackExportResult result;
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                PackSignature.ReserveHeader(output);
                result = WritePack(output);
                PackSignature.Sign(output);
            }
            File.Move(temp, path, overwrite: true);
            return result;
        }
        finally { File.Delete(temp); }
    }

    private PackExportResult WritePack(FileStream output)
    {
        var definitions = _overlays.GetAll();

        // Find the images and videos used by the designs
        var assetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var heroArt = 0;
        foreach (var definition in definitions)
        {
            assetNames.UnionWith(OverlayService.AssetNames(definition.DesignJson));

            heroArt += Regex.Matches(definition.DesignJson, "/media/heroes/").Count;
        }

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);

        var pack = new PackFile
        {
            Format = FormatName,
            Version = definitions.Any(d => NeedsDraftRenderer(d.DesignJson)) ? 2 : 1,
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
            if (!File.Exists(source)) throw new FileNotFoundException($"Missing overlay asset: {name}", source);

            zip.CreateEntryFromFile(source, "assets/" + name);
            written++;
        }

        return new PackExportResult(definitions.Count, written, heroArt);
    }

    // Older clients would display conditional layers for the entire overlay.
    private static bool NeedsDraftRenderer(string designJson)
    {
        using var design = JsonDocument.Parse(designJson);
        if (!design.RootElement.TryGetProperty("elements", out var elements)) return false;
        foreach (var layer in elements.EnumerateArray())
        {
            if (layer.TryGetProperty("trigger", out var trigger) && trigger.ValueKind == JsonValueKind.Object ||
                layer.TryGetProperty("type", out var type) && type.GetString() is "arrow" or "progress" ||
                layer.TryGetProperty("timerSource", out var source) && source.GetString() == "draft")
                return true;
            if (layer.TryGetProperty("anim", out var animation) && animation.ValueKind == JsonValueKind.Object &&
                animation.TryGetProperty("loop", out var loop) && loop.ValueKind == JsonValueKind.Object &&
                (loop.TryGetProperty("count", out var count) && count.ValueKind == JsonValueKind.Number && count.GetDouble() > 0 ||
                 loop.TryGetProperty("preset", out var preset) && preset.GetString() == "sweep"))
                return true;
        }
        return false;
    }

#endif

    // ---------- Import ----------

    private static PackFile ReadPack(ZipArchive zip)
    {
        var entry = zip.GetEntry("pack.json")
                    ?? throw new InvalidDataException("This is not an overlay pack (pack.json is missing).");

        if (entry.Length > 32L * 1024 * 1024)
            throw new InvalidDataException("The overlay pack manifest exceeds 32 MB.");
        using var stream = new MemoryStream();
        CopyEntry(entry, stream);
        stream.Position = 0;
        var pack = JsonSerializer.Deserialize<PackFile>(stream, Json);
        if (pack == null || pack.Format != FormatName)
            throw new InvalidDataException("This file is not an overlay pack made by this app.");

        if (pack.Version is not (1 or 2) || pack.Overlays == null || pack.Overlays.Any(o => o == null))
            throw new InvalidDataException("Unsupported or incomplete overlay pack.");
        return pack;
    }

    /// <summary>Looks inside a pack without importing anything.</summary>
    public PackInfo Inspect(string path)
    {
        using var input = File.OpenRead(path);
        PackSignature.Verify(input);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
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
        using var input = File.OpenRead(path);
        PackSignature.Verify(input);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var pack = ReadPack(zip);
        var existing = _overlays.GetAll().Select(o => o.Key).ToHashSet();

        using var db = new AppDbContext();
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
            OverlayService.SetDesign(db, overlay.Key, name, layer, overlay.DesignJson);
            existing.Add(overlay.Key);
            imported++;
        }

        // Only publish complete files. Keep existing assets if a later file or SQLite write fails.
        var added = new List<string>();
        long bytes = 0;
        try
        {
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) || entry.Name.Length == 0)
                    continue;
                var name = entry.FullName["assets/".Length..];
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name != Path.GetFileName(name))
                    throw new InvalidDataException("An asset has an invalid file name.");
                if (!AssetExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)) continue;
                var target = Path.Combine(AppPaths.OverlayAssets, name);
                if (entry.Length > 2L * 1024 * 1024 * 1024 - bytes)
                    throw new InvalidDataException("The expanded assets exceed 2 GB.");
                bytes += entry.Length;
                if (File.Exists(target))
                {
#if CLIENT
                    using var installed = File.OpenRead(target);
                    using var packed = entry.Open();
                    if (installed.Length != entry.Length || !SHA256.HashData(installed).AsSpan().SequenceEqual(SHA256.HashData(packed)))
                        throw new InvalidDataException($"A different asset named '{name}' is already installed. Ask the publisher to export the updated asset under a new name.");
#endif
                    continue;
                }
                var temp = Path.Combine(AppPaths.OverlayAssets, Guid.NewGuid().ToString("N") + ".upload");
                try
                {
                    using (var output = File.Create(temp)) CopyEntry(entry, output);
                    File.Move(temp, target);
                    added.Add(target);
                }
                finally { File.Delete(temp); }
            }
            db.SaveChanges();
        }
        catch
        {
            foreach (var pathAdded in added) File.Delete(pathAdded);
            throw;
        }
        return new PackImportResult(imported, skipped, added.Count);
    }

    private static void CopyEntry(ZipArchiveEntry entry, Stream output)
    {
        using var input = entry.Open();
        var buffer = new byte[81920];
        long remaining = entry.Length;
        int count;
        while ((count = input.Read(buffer)) != 0)
        {
            remaining -= count;
            if (remaining < 0) throw new InvalidDataException("An entry exceeds its declared length.");
            output.Write(buffer, 0, count);
        }
        if (remaining != 0) throw new InvalidDataException("The overlay pack is incomplete.");
    }
}
