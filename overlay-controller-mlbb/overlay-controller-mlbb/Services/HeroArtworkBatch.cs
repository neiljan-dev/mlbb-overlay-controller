using System.IO;
using MlbbOverlay.Data;

namespace MlbbOverlay.Services;

// Stage the entire edit/import before changing any file referenced by a saved hero.
// Keep stable filenames for existing designs and undo replacements if the database commit fails.
internal sealed class HeroArtworkBatch : IDisposable
{
    private sealed record Copy(string Staged, string Target)
    {
        public string? Backup { get; set; }
        public bool Installed { get; set; }
    }

    private readonly List<Copy> _copies = new();
    private readonly HashSet<string> _targets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _obsolete = new(StringComparer.OrdinalIgnoreCase);

    public string? Apply(string? current, ImageChange change, string heroName, string kind)
    {
        if (change.NewSourcePath == null)
        {
            if (!change.Clear) return current;
            Retire(current);
            return null;
        }

        var source = Path.GetFullPath(change.NewSourcePath);
        if (!ImageStore.IsImage(source)) throw new InvalidDataException("Choose a PNG, JPEG or WebP image.");
        var stem = ImageStore.ToSafeName(heroName) + "_" + kind;
        var extension = Path.GetExtension(source).ToLowerInvariant();
        var name = stem + extension;
        var target = Path.Combine(AppPaths.HeroImages, name);
        if (_targets.Contains(target) || (File.Exists(target)
            && !string.Equals(current, name, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(source, target, StringComparison.OrdinalIgnoreCase)))
        {
            name = stem + "_" + Guid.NewGuid().ToString("N") + extension;
            target = Path.Combine(AppPaths.HeroImages, name);
        }

        _targets.Add(target);
        if (!string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            var staged = Path.Combine(AppPaths.HeroImages, Guid.NewGuid().ToString("N") + ".tmp");
            _copies.Add(new Copy(staged, target));
            File.Copy(source, staged);
        }
        if (!string.Equals(current, name, StringComparison.OrdinalIgnoreCase)) Retire(current);
        return name;
    }

    public void Retire(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && Path.GetFileName(name) == name && ImageStore.IsImage(name))
            _obsolete.Add(Path.Combine(AppPaths.HeroImages, name));
    }

    public void Commit(AppDbContext db)
    {
        try
        {
            foreach (var copy in _copies)
            {
                if (File.Exists(copy.Target))
                {
                    copy.Backup = copy.Staged + ".bak";
                    File.Replace(copy.Staged, copy.Target, copy.Backup);
                }
                else File.Move(copy.Staged, copy.Target);
                copy.Installed = true;
            }
            db.SaveChanges();
        }
        catch
        {
            foreach (var copy in _copies.Where(c => c.Installed).Reverse())
            {
                if (copy.Backup != null) File.Move(copy.Backup, copy.Target, overwrite: true);
                else File.Delete(copy.Target);
            }
            throw;
        }
        foreach (var copy in _copies) DeleteIfPossible(copy.Backup);
        if (_obsolete.Count == 0) return;
        // Older databases may share a filename between heroes.
        foreach (var file in db.Heroes.Select(h => new { h.IconFile, h.SplashFile, h.FullBodyFile }))
        {
            foreach (var name in new[] { file.IconFile, file.SplashFile, file.FullBodyFile })
                if (name != null) _obsolete.Remove(Path.Combine(AppPaths.HeroImages, name));
        }
        foreach (var path in _obsolete) DeleteIfPossible(path);
    }

    public void Dispose()
    {
        foreach (var copy in _copies) DeleteIfPossible(copy.Staged);
    }

    private static void DeleteIfPossible(string? path)
    {
        if (path == null) return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
