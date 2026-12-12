using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MlbbOverlay.Services;

internal sealed record CropReading(BitmapSource Image, string Text, string? Value);
internal sealed record ObserverScan(DateTimeOffset At, IReadOnlyDictionary<string, CropReading> Crops,
    bool Live, bool Scoreboard, string Status, TowerCounter TowerMode);
internal sealed record ObserverDevice(string Label, string Id);

internal static partial class ObserverRecognition
{
    public static Task<BitmapSource> OpenImageAsync(string path, CancellationToken token) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using var input = File.OpenRead(path);
            return Decode(input);
        }, token);

    public static async Task<IReadOnlyList<ObserverDevice>> ListDevicesAsync(string ffmpeg, CancellationToken token)
    {
        // DirectShow's list operation exits without an output file. Device names are in stderr.
        var output = await RunAsync(ffmpeg, ["-hide_banner", "-list_devices", "true", "-f", "dshow", "-i", "dummy"],
            token, requireSuccess: false).ConfigureAwait(false);
        return VideoDevice().Matches(output.Error)
            .Where(match => !match.Groups[2].Value.Contains("{33D9A762-", StringComparison.OrdinalIgnoreCase))
            .Select(match => new ObserverDevice(match.Groups[1].Value,
                match.Groups[2].Success ? match.Groups[2].Value : match.Groups[1].Value))
            .DistinctBy(device => device.Id, StringComparer.Ordinal).ToArray();
    }

    public static async Task<BitmapSource> CaptureAsync(string ffmpeg, string device, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(device)) throw new InvalidOperationException("Select an approved DirectShow video device.");
        var frame = await RunAsync(ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin",
            "-f", "dshow", "-i", $"video={device}", "-an", "-frames:v", "1", "-f", "image2pipe", "-c:v", "png", "-threads:v", "1", "pipe:1"],
            token).ConfigureAwait(false);
        using var input = new MemoryStream(frame.Output, writable: false);
        return Decode(input);
    }

    public static Task<ObserverScan> ReadAsync(BitmapSource frame, DateTimeOffset at,
        ObserverLayout layout, CancellationToken token) => Task.Run(async () =>
    {
        layout.Validate();
        var version = await RunAsync(layout.Tesseract, ["--version"], token).ConfigureAwait(false);
        if (!Tesseract5().IsMatch(System.Text.Encoding.UTF8.GetString(version.Output)))
            throw new InvalidOperationException("The configured OCR executable did not report Tesseract 5.");

        var readings = new Dictionary<string, CropReading>();
        using var workers = new SemaphoreSlim(4);
        async Task<CropReading> RecognizeAsync(string key, string? alphabet = null)
        {
            await workers.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var crop = Crop(frame, layout.Crops[key]);
                var image = new TransformedBitmap(crop, new ScaleTransform(2, 2));
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var bytes = new MemoryStream();
                encoder.Save(bytes);
                var args = new List<string> { "stdin", "stdout", "-l", "eng", "--psm", "7" };
                if (alphabet != null) args.AddRange(["-c", "tessedit_char_whitelist=" + alphabet]);
                var result = await RunAsync(layout.Tesseract, args, token, bytes.ToArray()).ConfigureAwait(false);
                var text = System.Text.Encoding.UTF8.GetString(result.Output).Trim();
                return new(crop, text, ParseValue(key, text, layout.MaxTowers));
            }
            finally { workers.Release(); }
        }

        async Task ReadAllAsync(IEnumerable<string> keys, Func<string, string?> alphabet)
        {
            var results = await Task.WhenAll(keys.Select(async key =>
                (Key: key, Reading: await RecognizeAsync(key, alphabet(key)).ConfigureAwait(false)))).ConfigureAwait(false);
            foreach (var result in results) readings[result.Key] = result.Reading;
        }

        await ReadAllAsync([ObserverLayout.Live, ObserverLayout.Replay], _ => null).ConfigureAwait(false);
        var replay = MatchesMarker(readings[ObserverLayout.Replay].Text, layout.ReplayText);
        if (replay || !MatchesMarker(readings[ObserverLayout.Live].Text, layout.LiveText))
            return new ObserverScan(at, readings, false, false,
                replay ? "Replay detected. OCR updates held." : "Expected live HUD marker missing. OCR updates held.", layout.TowerMode);

        await ReadAllAsync(ObserverLayout.Counters.Append(ObserverLayout.Scoreboard), key =>
            key == ObserverLayout.Scoreboard ? null : key.EndsWith(" gold", StringComparison.Ordinal) ? "0123456789.kK" : "0123456789").ConfigureAwait(false);
        var scoreboard = MatchesMarker(readings[ObserverLayout.Scoreboard].Text, layout.ScoreboardText);
        if (scoreboard) await ReadAllAsync(ObserverLayout.Rows, _ => "0123456789/").ConfigureAwait(false);
        return new ObserverScan(at, readings, true, scoreboard,
            scoreboard ? "Live HUD and scoreboard visible." : "Live HUD visible. Scoreboard readings held.", layout.TowerMode);
    }, token);

    public static string? ParseValue(string key, string raw, int maxTowers)
    {
        var value = raw.Trim();
        if (key.EndsWith(" gold", StringComparison.Ordinal))
        {
            if (!GoldValue().IsMatch(value)) return null;
            var thousands = value.EndsWith("k", StringComparison.OrdinalIgnoreCase);
            var digits = thousands ? value[..^1] : value;
            if (!decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
                amount * (thousands ? 1000 : 1) > 500_000) return null;
            return value.ToLowerInvariant();
        }
        if (key.EndsWith(" towers", StringComparison.Ordinal))
            return Counter(value, maxTowers, out var towers) ? towers.ToString(CultureInfo.InvariantCulture) : null;
        if (key.Contains(" row ", StringComparison.Ordinal))
        {
            var fields = value.Split('/', StringSplitOptions.TrimEntries);
            return fields.Length == 3 && fields.All(field => Counter(field, 99, out _))
                ? string.Join('/', fields.Select(field => int.Parse(field, CultureInfo.InvariantCulture))) : null;
        }
        return null;
    }

    public static BitmapSource Crop(BitmapSource frame, HudCrop crop)
    {
        var x = crop.X * frame.PixelWidth / ObserverLayout.Width;
        var y = crop.Y * frame.PixelHeight / ObserverLayout.Height;
        var width = Math.Max(1, (crop.X + crop.Width) * frame.PixelWidth / ObserverLayout.Width - x);
        var height = Math.Max(1, (crop.Y + crop.Height) * frame.PixelHeight / ObserverLayout.Height - y);
        return CopyPixels(frame, new Int32Rect(x, y, width, height));
    }

    private static bool Counter(string text, int max, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0 && value <= max;

    private static bool MatchesMarker(string found, string expected) =>
        string.Equals(Whitespace().Replace(found, " ").Trim(), Whitespace().Replace(expected, " ").Trim(), StringComparison.OrdinalIgnoreCase);

    private static BitmapSource Decode(Stream stream)
    {
        var decoded = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var bitmap = new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0);
        // Decoder-backed frames retain thread-affine WIC state even when frozen.
        return CopyPixels(bitmap, new Int32Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
    }

    private static BitmapSource CopyPixels(BitmapSource source, Int32Rect area)
    {
        var stride = checked(area.Width * 4);
        var pixels = new byte[checked(stride * area.Height)];
        source.CopyPixels(area, pixels, stride, 0);
        var copy = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        copy.Freeze();
        return copy;
    }

    private static async Task<(byte[] Output, string Error)> RunAsync(string executable, IEnumerable<string> arguments,
        CancellationToken token, byte[]? input = null, bool requireSuccess = true)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, RedirectStandardInput = input != null
        };
        info.Environment["OMP_THREAD_LIMIT"] = "1";
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        Process process;
        try { process = Process.Start(info) ?? throw new IOException($"Could not start {executable}."); }
        catch (Win32Exception ex) { throw new IOException($"Could not start {executable}. Check its path and installation.", ex); }
        using (process)
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
        using (var output = new MemoryStream())
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            var cancel = deadline.Token;
            using var stop = cancel.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            });
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output, cancel);
            var errors = process.StandardError.ReadToEndAsync(cancel);
            try
            {
                if (input != null)
                {
                    await process.StandardInput.BaseStream.WriteAsync(input, cancel).ConfigureAwait(false);
                    process.StandardInput.Close();
                }
                await Task.WhenAll(copy, errors, process.WaitForExitAsync(cancel)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new IOException($"{executable} timed out.");
            }
            var error = await errors.ConfigureAwait(false);
            if (requireSuccess && process.ExitCode != 0)
                throw new IOException($"{Path.GetFileName(executable)} failed: {error.Trim()[..Math.Min(400, error.Trim().Length)]}");
            return (output.ToArray(), error);
        }
    }

    [GeneratedRegex("(?im)^.*?\\][ \\t]+\"([^\"]+)\"[ \\t]+\\((?:video|none)\\)[^\\r\\n]*(?:\\r?\\n[^\\r\\n]*?Alternative name \"([^\"]+)\")?")]
    private static partial Regex VideoDevice();
    [GeneratedRegex(@"(?im)^tesseract\s+v?5\.")]
    private static partial Regex Tesseract5();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
    [GeneratedRegex(@"\A(?:[0-9]{1,6}|[0-9]{1,3}(?:\.[0-9]{1,3})?[kK])\z")]
    private static partial Regex GoldValue();
}
