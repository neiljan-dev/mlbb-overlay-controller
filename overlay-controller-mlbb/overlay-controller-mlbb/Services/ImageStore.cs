using System.IO;

namespace MlbbOverlay.Services;

/// <summary>Copies images into the app's folders and deletes them again.</summary>
public class ImageStore
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".webp"];

    public static bool IsImage(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>"Yi Sun-shin" becomes "Yi_Sun-shin" (safe for file names).</summary>
    public static string ToSafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray();
        return new string(chars);
    }

    /// <summary>Copies a team logo in under a unique name and returns the file name.</summary>
    public string SaveLogo(string sourcePath)
    {
        var fileName = $"{Guid.NewGuid():N}{Path.GetExtension(sourcePath).ToLowerInvariant()}";
        if (!IsImage(sourcePath)) throw new InvalidDataException("Choose a PNG, JPEG or WebP image.");
        File.Copy(sourcePath, Path.Combine(AppPaths.LogoImages, fileName));
        return fileName;
    }
}