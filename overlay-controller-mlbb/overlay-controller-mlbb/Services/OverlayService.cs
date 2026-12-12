using Microsoft.EntityFrameworkCore;
using MlbbOverlay.Data;
using MlbbOverlay.Models;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MlbbOverlay.Services;

/// <summary>Saves and loads the overlays designed in the editor. (Overlay packs come in Milestone 9C.)</summary>
public class OverlayService
{
    public List<OverlayLibraryEntry> GetLibraryEntries()
    {
        using var db = new AppDbContext();
        return db.OverlayDefinitions.AsNoTracking().OrderBy(o => o.DisplayName)
            .Select(o => new OverlayLibraryEntry(o.Key, o.DisplayName, o.Layer, o.UpdatedAt)).ToList();
    }

    public List<OverlayDefinition> GetAll()
    {
        using var db = new AppDbContext();
        return db.OverlayDefinitions.AsNoTracking().OrderBy(o => o.Key).ToList();
    }

    /// <summary>The saved design (JSON text) of an overlay, or null if it was never designed.</summary>
    public string? GetDesignJson(string key)
    {
        using var db = new AppDbContext();
        return db.OverlayDefinitions.AsNoTracking().FirstOrDefault(o => o.Key == key)?.DesignJson;
    }

#if !CLIENT
    public void Save(string key, string displayName, string layer, string designJson)
    {
        using var db = new AppDbContext();
        SetDesign(db, key, displayName, layer, designJson);
        db.SaveChanges();
    }

#endif

    internal static void SetDesign(AppDbContext db, string key, string displayName, string layer, string designJson)
    {
        using var doc = JsonDocument.Parse(designJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("elements", out var elements) || elements.ValueKind != JsonValueKind.Array ||
            elements.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.Object))
            throw new InvalidDataException($"Overlay '{key}' contains an invalid design.");

        var row = db.OverlayDefinitions.Local.FirstOrDefault(o => o.Key == key)
            ?? db.OverlayDefinitions.FirstOrDefault(o => o.Key == key);
        if (row == null)
        {
            row = new OverlayDefinition { Key = key };
            db.OverlayDefinitions.Add(row);
        }

        row.DisplayName = displayName;
        row.Layer = layer;
        row.DesignJson = designJson;
        row.UpdatedAt = DateTime.UtcNow;
    }

#if !CLIENT
    public void Delete(string key)
    {
        using var db = new AppDbContext();
        var row = db.OverlayDefinitions.FirstOrDefault(o => o.Key == key);
        if (row == null) return;

        db.OverlayDefinitions.Remove(row);
        db.SaveChanges();
    }

#endif

    /// <summary>Is there a hand-coded file in wwwroot/handcoded for this overlay?</summary>
    public static bool HasHandcodedFile(string key)
    {
        var folder = Path.Combine(AppPaths.WebRoot, "handcoded");
        if (File.Exists(Path.Combine(folder, key + ".html"))) return true;

        // kill.2 ... kill.5 share kill.html
        return Regex.IsMatch(key, @"^kill\.\d+$") && File.Exists(Path.Combine(folder, "kill.html"));
    }

#if !CLIENT
    public HashSet<string> GetUsedAssets()
    {
        using var db = new AppDbContext();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var json in db.OverlayDefinitions.AsNoTracking().Select(o => o.DesignJson))
            names.UnionWith(AssetNames(json));
        return names;
    }

#endif

    internal static IEnumerable<string> AssetNames(string designJson)
    {
        // Parse strings so escaped Unicode and JSON-escaped slashes match the media URL on disk.
        using var doc = JsonDocument.Parse(designJson);
        return ReadNames(doc.RootElement).ToList();

        static IEnumerable<string> ReadNames(JsonElement element)
        {
            const string prefix = "/media/assets/";
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var field in element.EnumerateObject())
                        foreach (var name in ReadNames(field.Value)) yield return name;
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        foreach (var name in ReadNames(item)) yield return name;
                    break;
                case JsonValueKind.String:
                    var value = element.GetString()!;
                    if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        var name = Uri.UnescapeDataString(value[prefix.Length..].Split('?', '#')[0]);
                        if (name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name != "." && name != "..")
                            yield return name;
                    }
                    break;
            }
        }
    }
}
