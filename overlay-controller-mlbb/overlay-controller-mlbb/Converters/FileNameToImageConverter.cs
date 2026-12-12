using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using MlbbOverlay.Services;
using Microsoft.Extensions.Caching.Memory;

namespace MlbbOverlay.Converters;

public class FileNameToImageConverter : IValueConverter
{
    // Reuse decoded thumbnails across the picker, draft and database. Full artwork stays uncached.
    private readonly MemoryCache _thumbnails = new(new MemoryCacheOptions { SizeLimit = 16 * 1024 * 1024 });

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string name || string.IsNullOrWhiteSpace(name)) return null;

        var parts = (parameter as string ?? "hero").Split('|');
        var kind = parts[0];
        var width = parts.Length > 1 && int.TryParse(parts[1], out var w) ? w : 0;

        var path = kind switch
        {
            "path" => name,
            "logo" => Path.Combine(AppPaths.LogoImages, name),
            "asset" => Path.Combine(AppPaths.OverlayAssets, name),
            _ => Path.Combine(AppPaths.HeroImages, name)
        };

        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            var key = (path, width, file.Length, file.LastWriteTimeUtc);
            bool thumbnail = width is > 0 and <= 256;
            if (thumbnail && _thumbnails.TryGetValue(key, out BitmapImage? cached)) return cached;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;                  
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;   
            if (width > 0) bitmap.DecodePixelWidth = width;
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();
            if (thumbnail)
            {
                long bytes = (long)bitmap.PixelWidth * bitmap.PixelHeight * Math.Max(4, (bitmap.Format.BitsPerPixel + 7) / 8);
                _thumbnails.Set(key, bitmap, new MemoryCacheEntryOptions().SetSize(bytes).SetSlidingExpiration(TimeSpan.FromMinutes(5)));
            }
            return bitmap;
        }
        catch
        {
            return null;   
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}