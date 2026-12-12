using Microsoft.EntityFrameworkCore;
using MlbbOverlay.Data;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

/// <summary>What to do with one image when saving: use a new file, clear it, or (both empty) keep it.</summary>
public record ImageChange(string? NewSourcePath, bool Clear);

public class HeroService
{
    public List<Hero> GetAll()
    {
        using var db = new AppDbContext();
        return db.Heroes.AsNoTracking().OrderBy(h => h.Name).ToList();
    }

    public bool NameExists(string name, int exceptId)
    {
        using var db = new AppDbContext();
        var n = name.Trim().ToLower();
        return db.Heroes.Any(h => h.Name.ToLower() == n && h.Id != exceptId);
    }

    /// <summary>Adds a hero (Id = 0) or updates an existing one.</summary>
    public void Save(Hero hero, ImageChange icon, ImageChange splash, ImageChange fullBody)
    {
        using var db = new AppDbContext();

        using var artwork = new HeroArtworkBatch();
        Hero entity;
        if (hero.Id == 0)
        {
            entity = new Hero();
            db.Heroes.Add(entity);
        }
        else
        {
            entity = db.Heroes.Find(hero.Id) ?? throw new InvalidOperationException("Hero no longer exists.");
        }

        entity.SplashFrame = hero.SplashFrame;
        entity.BanFrame = hero.BanFrame;
        entity.Name = hero.Name.Trim();
        entity.Role = hero.Role;
        entity.IconFile = artwork.Apply(entity.IconFile, icon, entity.Name, "icon");
        entity.SplashFile = artwork.Apply(entity.SplashFile, splash, entity.Name, "splash");
        entity.FullBodyFile = artwork.Apply(entity.FullBodyFile, fullBody, entity.Name, "full");

        artwork.Commit(db);
    }

    public void Delete(int id)
    {
        using var db = new AppDbContext();
        var hero = db.Heroes.Find(id);
        if (hero == null) return;

        using var artwork = new HeroArtworkBatch();
        artwork.Retire(hero.IconFile);
        artwork.Retire(hero.SplashFile);
        artwork.Retire(hero.FullBodyFile);

        db.Heroes.Remove(hero);
        artwork.Commit(db);
    }
}
