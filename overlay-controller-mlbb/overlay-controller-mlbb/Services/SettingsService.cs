using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MlbbOverlay.Models;

namespace MlbbOverlay.Services;

public class SettingsService
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private string? _protectedPassword;
    private bool _preserveUnreadable;
    public AppSettings Current { get; private set; } = new();
    public string? LoadWarning { get; private set; }

    public SettingsService() : this(AppPaths.SettingsFile) { }

    internal SettingsService(string path)
    {
        _path = path;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            var saved = root.Deserialize<AppSettings>() ?? throw new JsonException("The settings file is empty.");
            Current = saved with
            {
                ObsHost = string.IsNullOrWhiteSpace(saved.ObsHost) ? "127.0.0.1" : saved.ObsHost.Trim(),
                ObsPassword = saved.ObsPassword ?? "",
                ObsPort = saved.ObsPort is >= 1 and <= 65535 ? saved.ObsPort : 4455,
                ServerPort = saved.ServerPort is >= 1 and <= 65535 ? saved.ServerPort : AppSettings.DefaultServerPort,
                QueueMode = Enum.IsDefined(saved.QueueMode) ? saved.QueueMode : QueueMode.Sequential,
                EventDurationMs = Math.Clamp(saved.EventDurationMs, 500, 30000),
                MaxQueueLength = Math.Clamp(saved.MaxQueueLength, 1, 50),
                Hotkeys = saved.Hotkeys ?? new()
            };
            if (root.TryGetProperty("ProtectedObsPassword", out var secret) && secret.ValueKind == JsonValueKind.String)
            {
                _protectedPassword = secret.GetString();
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(_protectedPassword!), null, DataProtectionScope.CurrentUser);
                Current.ObsPassword = Encoding.UTF8.GetString(bytes);
            }
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _preserveUnreadable = true;
            LoadWarning = "Could not load controller settings. Using defaults. " + ex.Message;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            LoadWarning = "Re-enter the OBS password in Connection settings to connect from this Windows account.";
        }
    }

    // Publish the new preferences only after their replacement file is complete.
    public bool TrySave(AppSettings next, out string message, bool replacePassword = false)
    {
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var secret = _protectedPassword;
            if (replacePassword || secret == null || next.ObsPassword != Current.ObsPassword)
                secret = next.ObsPassword.Length == 0 ? null : Convert.ToBase64String(
                    ProtectedData.Protect(Encoding.UTF8.GetBytes(next.ObsPassword), null, DataProtectionScope.CurrentUser));

            var document = JsonSerializer.SerializeToNode(next)!.AsObject();
            document.Remove(nameof(AppSettings.ObsPassword));
            if (secret != null) document["ProtectedObsPassword"] = secret;
            File.WriteAllText(temp, document.ToJsonString(Json));
            if (_preserveUnreadable && File.Exists(_path)) File.Replace(temp, _path, _path + ".damaged");
            else File.Move(temp, _path, overwrite: true);
            _preserveUnreadable = false;
            _protectedPassword = secret;
            Current = next;
            message = "";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            message = "Could not save settings. " + ex.Message;
            return false;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
