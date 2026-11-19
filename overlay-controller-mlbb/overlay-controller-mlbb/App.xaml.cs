using System.Windows;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MlbbOverlay.Data;
using MlbbOverlay.Services;
using MlbbOverlay.ViewModels;

namespace MlbbOverlay;

public partial class App : Application
{
    public static IServiceProvider Provider { get; private set; } = null!;

    private static string? HeroUrl(string? file) =>
        string.IsNullOrEmpty(file) ? null : "/media/heroes/" + Uri.EscapeDataString(file);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppPaths.EnsureCreated();

        // Create or update the database tables
        try
        {
            using var db = new AppDbContext();
            db.Database.Migrate();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not open the database:\n\n" + ex.Message,
                            "Startup error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        // Register everything the app needs. New services go ABOVE BuildServiceProvider().
        var services = new ServiceCollection();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<Navigator>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<ImageStore>();
        services.AddSingleton<HeroService>();
        services.AddSingleton<BulkImportService>();
        services.AddSingleton<ProfileService>();
        services.AddSingleton<OverlayService>();
        services.AddSingleton<OverlayPackService>();
        services.AddSingleton<MatchStateService>();
        services.AddSingleton<AutoSaveService>();
        services.AddSingleton<WebServerHost>();
        services.AddSingleton<ObsService>();
        services.AddSingleton<OverlayDirector>();
        services.AddSingleton<GameActionService>();
        services.AddSingleton<HotkeyService>();

        services.AddSingleton<MainViewModel>();
        services.AddTransient<MainMenuViewModel>();
        services.AddTransient<BracketViewModel>();
        services.AddTransient<DatabaseViewModel>();
        services.AddTransient<TeamSetupViewModel>();
        services.AddTransient<ConnectionViewModel>();
        services.AddTransient<ControllerViewModel>();
        services.AddTransient<HeroSelectionViewModel>();
        services.AddTransient<GameStateViewModel>();
        services.AddTransient<ControllerSettingsViewModel>();
        services.AddTransient<OverlayTesterViewModel>();
        services.AddTransient<DesignListViewModel>();

        services.AddSingleton<MainWindow>();
        Provider = services.BuildServiceProvider();

        // A saved match from last time? Offer to restore it, then start saving again.
        var autoSave = Provider.GetRequiredService<AutoSaveService>();
        var matchState = Provider.GetRequiredService<MatchStateService>();
        var saved = autoSave.Load();
        if (saved != null && saved.HasTeams())
        {
            var answer = MessageBox.Show(
                (autoSave.LoadedBackup ? "The latest save is unavailable. The previous save contains:" : "A saved match was found:") +
                "\n\n" + saved.Summary() + "\n\nRestore it?",
                "Restore match", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (answer == MessageBoxResult.Yes) matchState.Replace(saved);
        }
        else if (autoSave.LoadWarning != null)
        {
            MessageBox.Show(autoSave.LoadWarning + "\n\nStarting without a restored match.",
                "Match recovery", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        autoSave.Start();

        // Start the overlay server and the OBS connection
        var settings = Provider.GetRequiredService<SettingsService>();
        var director = Provider.GetRequiredService<OverlayDirector>();
        var overlays = Provider.GetRequiredService<OverlayService>();
        var heroes = Provider.GetRequiredService<HeroService>();
        var server = Provider.GetRequiredService<WebServerHost>();

        // What the web server needs from the app: saved designs, sample data and the hero list (for the editor)
        server.DesignProvider = key => overlays.GetDesignJson(key);
        server.SampleDataProvider = () => EditorSampleData.Create(matchState.State);
        server.HeroListProvider = () => heroes.GetAll().Select(h => new
        {
            id = h.Id,
            name = h.Name,
            role = h.Role.ToString(),
            icon = HeroUrl(h.IconFile),
            splash = HeroUrl(h.SplashFile),
            full = HeroUrl(h.FullBodyFile)
        }).ToList();
        server.AssetUsageProvider = name => overlays.IsAssetUsed(name);

        _ = server.StartAsync(settings.Current.ServerPort, () => director.GetSnapshot());
        Provider.GetRequiredService<ObsService>().Start();

        var window = Provider.GetRequiredService<MainWindow>();
        MainWindow = window;

        // Hotkeys listen to this window's keyboard
        Provider.GetRequiredService<HotkeyService>().Attach(window);

        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (Provider != null)
        {
            try { Provider.GetRequiredService<AutoSaveService>().SaveNow(); }
            catch { }
            try { Task.Run(() => Provider.GetRequiredService<WebServerHost>().StopAsync()).Wait(TimeSpan.FromSeconds(3)); }
            catch { }
            try { Provider.GetRequiredService<ObsService>().Stop(); }
            catch { }
        }
        base.OnExit(e);
    }
}
