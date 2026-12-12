using System.IO;
using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using MlbbOverlay.Models;
using System.Security.Cryptography;

namespace MlbbOverlay.Services;

/// <summary>Runs the small web server inside the app: serves the overlay page, images and the SignalR hub.</summary>
public partial class WebServerHost : ObservableObject
{
    private WebApplication? _app;
    private IHubContext<OverlayHub>? _hub;

    public ClientTracker Clients { get; } = new();
    public int Port { get; private set; }
    public string OverlayUrl => $"http://127.0.0.1:{Port}/overlay";

    /// <summary>Set by the app: returns the saved design (JSON text) of an overlay, or null.</summary>
    public Func<string, string?>? DesignProvider { get; set; }

#if !CLIENT
    /// <summary>Set by the app: sample values for every placeholder (used by the editor).</summary>
    public Func<Dictionary<string, string>>? SampleDataProvider { get; set; }

    /// <summary>Set by the app: the list of heroes with their picture URLs (used by the editor).</summary>
    public Func<object>? HeroListProvider { get; set; }
    /// <summary>Set by the app: is this image/video used by a saved overlay?</summary>
    public Func<HashSet<string>>? UsedAssetsProvider { get; set; }

#endif

    [ObservableProperty] private string _statusText = "Overlay server: starting...";
    [ObservableProperty] private bool _isRunning;

    private static readonly HashSet<string> AssetTypes = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg", ".webm" };

    private static readonly FileExtensionContentTypeProvider ContentTypes = CreateContentTypes();

    private static FileExtensionContentTypeProvider CreateContentTypes()
    {
        var provider = new FileExtensionContentTypeProvider();
        provider.Mappings[".webp"] = "image/webp";
        provider.Mappings[".webm"] = "video/webm";
        provider.Mappings[".woff2"] = "font/woff2";
        return provider;
    }

    // No caching, so edits to overlay files show up as soon as the page reloads
    private static StaticFileOptions Options(string? folder = null, string? requestPath = null)
    {
        var options = new StaticFileOptions
        {
            ContentTypeProvider = ContentTypes,
            OnPrepareResponse = ctx =>
            {
                var headers = ctx.Context.Response.Headers;
                headers.CacheControl = "no-cache";
                headers.XContentTypeOptions = "nosniff";
                if (folder != null) headers.ContentSecurityPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:";
            }
        };
        if (folder != null)
        {
            options.FileProvider = new PhysicalFileProvider(folder);
            options.RequestPath = requestPath ?? "";
        }
        return options;
    }

    public async Task StartAsync(int port, Func<bool, SnapshotMessage> snapshotProvider)
    {
        Port = port;
        WebApplication? app = null;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = AppContext.BaseDirectory,
                WebRootPath = AppPaths.WebRoot
            });

            builder.Logging.ClearProviders();

            // Listen only on this PC. For the phone remote (later) this becomes IPAddress.Any.
            builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, port));

            builder.Services.AddSingleton<SnapshotSource>(new SnapshotSource(snapshotProvider));
            builder.Services.AddSingleton<ClientTracker>(Clients);
            builder.Services.AddSignalR().AddJsonProtocol(o =>
            {
                o.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                o.PayloadSerializerOptions.DictionaryKeyPolicy = null;   // keep "blue.name" as it is
            });

            app = builder.Build();

            app.Use(async (context, next) =>
            {
                // The desktop and OBS use loopback. Only the local editor may modify media from a browser.
#if CLIENT
                if (context.Request.Path.StartsWithSegments("/editor"))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
#endif
                var host = context.Request.Host.Host;
                var origin = context.Request.Headers.Origin;
                if (!(host == "127.0.0.1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) ||
                    (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) &&
                     origin.Count != 0 && !string.Equals(origin.ToString(), $"http://{context.Request.Host}", StringComparison.OrdinalIgnoreCase)))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                await next();
            });

            app.UseStaticFiles(Options());                                         // wwwroot
            app.UseStaticFiles(Options(AppPaths.HeroImages, "/media/heroes"));     // hero pictures
            app.UseStaticFiles(Options(AppPaths.LogoImages, "/media/logos"));      // team logos
            app.UseStaticFiles(Options(AppPaths.OverlayAssets, "/media/assets"));  // images used by overlays

            app.MapGet("/overlay", async (HttpContext context) =>
            {
                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.SendFileAsync(Path.Combine(AppPaths.WebRoot, "overlay", "index.html"));
            });


#if !CLIENT
            // ---- Editor ----
            app.MapGet("/editor", async (HttpContext context) =>
            {
                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.SendFileAsync(Path.Combine(AppPaths.WebRoot, "editor", "index.html"));
            });

#endif
            app.MapGet("/api/preview-data", () => Results.Json(OverlaySampleData.Create(new MatchState())));

            // The saved design of one overlay (404 = never designed)
            app.MapGet("/api/overlays/{key}", async (HttpContext context, string key) =>
            {
                var json = DesignProvider?.Invoke(key);
                if (json == null)
                {
                    context.Response.StatusCode = 404;
                    return;
                }
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsync(json);
            });

#if !CLIENT
            // Sample values for every placeholder
            app.MapGet("/api/dummydata", async (HttpContext context) =>
            {
                var data = SampleDataProvider?.Invoke() ?? new Dictionary<string, string>();
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsync(JsonSerializer.Serialize(data));
            });

            // The images already uploaded for overlays
            app.MapGet("/api/assets", async (HttpContext context) =>
            {
                var files = new DirectoryInfo(AppPaths.OverlayAssets).GetFiles()
                    .Where(f => AssetTypes.Contains(f.Extension))
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Select(f => new
                    {
                        name = f.Name,
                        url = "/media/assets/" + Uri.EscapeDataString(f.Name),
                        kind = f.Extension.ToLowerInvariant() == ".webm" ? "video" : "image"
                    });
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsync(JsonSerializer.Serialize(files));
            });

            // Upload an image or video (the file is the request body, the name is in ?name=).
            // A file identical to one you already have is not stored twice.
            app.MapPost("/api/assets", async (HttpContext context) =>
            {
                var rawName = context.Request.Query["name"].ToString();
                var extension = Path.GetExtension(rawName).ToLowerInvariant();

                if (!AssetTypes.Contains(extension))
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsync("Unsupported file type.");
                    return;
                }

                var safe = string.Concat(Path.GetFileNameWithoutExtension(rawName)
                    .Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_'));
                if (safe.Length == 0) safe = "image";
                if (safe.Length > 100) safe = safe[..100];

                // Save to a temporary file first
                var temp = Path.Combine(AppPaths.OverlayAssets, Guid.NewGuid().ToString("N") + ".upload");
                try
                {
                    await using (var tempFile = File.Create(temp))
                    {
                        await context.Request.Body.CopyToAsync(tempFile, context.RequestAborted);
                    }

                    var length = new FileInfo(temp).Length;
                    byte[] hash;
                    await using (var tempStream = File.OpenRead(temp))
                    {
                        hash = await SHA256.HashDataAsync(tempStream, context.RequestAborted);
                    }

                    // Do we already have this exact file?
                    string? fileName = null;
                    foreach (var existing in new DirectoryInfo(AppPaths.OverlayAssets).GetFiles())
                    {
                        if (!existing.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase) || existing.Length != length) continue;

                        await using var existingStream = existing.OpenRead();
                        var existingHash = await SHA256.HashDataAsync(existingStream, context.RequestAborted);
                        if (existingHash.AsSpan().SequenceEqual(hash.AsSpan()))
                        {
                            fileName = existing.Name;
                            break;
                        }
                    }

                    if (fileName == null)
                    {
                        fileName = $"{Guid.NewGuid().ToString("N")[..6]}_{safe}{extension}";
                        File.Move(temp, Path.Combine(AppPaths.OverlayAssets, fileName));
                    }

                    context.Response.ContentType = "application/json; charset=utf-8";
                    await context.Response.WriteAsync(JsonSerializer.Serialize(
                        new { name = fileName, url = "/media/assets/" + Uri.EscapeDataString(fileName) }));
                }
                finally { File.Delete(temp); }
            });

            // Delete one uploaded file (refused if a saved overlay uses it)
            app.MapDelete("/api/assets", async (HttpContext context) =>
            {
                var name = Path.GetFileName(context.Request.Query["name"].ToString());
                var path = Path.Combine(AppPaths.OverlayAssets, name);

                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !AssetTypes.Contains(Path.GetExtension(name)) || !File.Exists(path))
                {
                    context.Response.StatusCode = 404;
                    return;
                }
                if (UsedAssetsProvider == null || UsedAssetsProvider().Contains(name))
                {
                    context.Response.StatusCode = 409;
                    await context.Response.WriteAsync("A saved overlay uses this file. Remove it from that overlay first.");
                    return;
                }

                File.Delete(path);
                context.Response.StatusCode = 204;
            });

            // Delete every file that no saved overlay uses. The body lists names to keep (used by the design being edited).
            app.MapPost("/api/assets/cleanup", async (HttpContext context) =>
            {
                var keep = (await JsonSerializer.DeserializeAsync<string[]>(context.Request.Body) ?? [])
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                if (UsedAssetsProvider == null) { context.Response.StatusCode = 503; return; }
                keep.UnionWith(UsedAssetsProvider());
                var removed = 0;
                foreach (var file in new DirectoryInfo(AppPaths.OverlayAssets).GetFiles())
                {
                    if (!AssetTypes.Contains(file.Extension) || keep.Contains(file.Name)) continue;

                    try { file.Delete(); removed++; }
                    catch { /* in use: leave it */ }
                }

                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsync(JsonSerializer.Serialize(new { removed }));
            });
            // The heroes of your Database (for "Hero art" in the editor)
            app.MapGet("/api/heroes", async (HttpContext context) =>
            {
                var list = HeroListProvider?.Invoke() ?? Array.Empty<object>();
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsync(JsonSerializer.Serialize(list));
            });
#endif
            app.MapHub<OverlayHub>("/hub");

            await app.StartAsync();

            _app = app;
            _hub = app.Services.GetRequiredService<IHubContext<OverlayHub>>();
            IsRunning = true;
            StatusText = $"Overlay server: running on port {port}";
        }
        catch (Exception ex)
        {
            IsRunning = false;
            StatusText = "Overlay server unavailable · " + ex.GetBaseException().Message.Split('\n')[0];
            if (app != null) await app.DisposeAsync();
        }
    }

    public async Task StopAsync()
    {
        var app = _app;
        _app = null;
        _hub = null;
        IsRunning = false;

        if (app == null) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await app.StopAsync(cts.Token);
        }
        catch (OperationCanceledException) { }
        finally { await app.DisposeAsync(); }
    }

    /// <summary>Sends a command to every connected overlay page.</summary>
    public Task SendAsync(string method, object? payload = null, bool rehearsal = false)
    {
        var hub = _hub;
        if (hub == null) return Task.CompletedTask;

        var output = hub.Clients.Group(rehearsal ? OverlayHub.Rehearsal : OverlayHub.Broadcast);
        return payload == null
            ? output.SendAsync(method)
            : output.SendAsync(method, payload);
    }
}