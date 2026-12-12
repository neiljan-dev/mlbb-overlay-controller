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

    private ResourceDictionary? _contrastPalette;

    private void ApplyContrast()
    {
        if (SystemParameters.HighContrast && _contrastPalette == null)
        {
            _contrastPalette = new ResourceDictionary { Source = new Uri("Themes/HighContrast.xaml", UriKind.Relative) };
            Resources.MergedDictionaries.Add(_contrastPalette);
        }
        else if (!SystemParameters.HighContrast && _contrastPalette != null)
        {
            Resources.MergedDictionaries.Remove(_contrastPalette);
            _contrastPalette = null;
        }
    }

    private void OnSystemAppearanceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.HighContrast)) Dispatcher.InvokeAsync(ApplyContrast);
    }

    private Task _serverStart = Task.CompletedTask;
#if CLIENT
    private bool _autosaveStarted;
#endif

    private static string? HeroUrl(string? file) =>
        string.IsNullOrEmpty(file) ? null : "/media/heroes/" + Uri.EscapeDataString(file);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplyContrast();
        SystemParameters.StaticPropertyChanged += OnSystemAppearanceChanged;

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
        services.AddSingleton<LiveStatService>();
        services.AddSingleton<OverlayDirector>();
        services.AddSingleton<BroadcastChecks>();
        services.AddSingleton<GameActionService>();
        services.AddSingleton<HotkeyService>();

        services.AddSingleton<MainViewModel>();
        services.AddTransient<BracketViewModel>();
        services.AddTransient<DatabaseViewModel>();
        services.AddTransient<TeamSetupViewModel>();
        services.AddTransient<ConnectionViewModel>();
        services.AddTransient<ControllerViewModel>();
        services.AddTransient<HeroSelectionViewModel>();
        services.AddTransient<GameStateViewModel>();
        services.AddTransient<ControllerSettingsViewModel>();
        services.AddTransient<OverlayTesterViewModel>();
#if CLIENT
        services.AddTransient<PackLibraryViewModel>();
        const string templates = "Themes/ClientViews.xaml";
#else
        services.AddTransient<DesignListViewModel>();
        const string templates = "Themes/AdminViews.xaml";
#endif
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(templates, UriKind.Relative) });

        services.AddSingleton<MainWindow>();
        Provider = services.BuildServiceProvider();

        var window = Provider.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();

        try
        {
            await Task.Run(() =>
            {
                AppPaths.EnsureCreated();
                using var db = new AppDbContext();
                db.Database.Migrate();
            });
        }
        catch (Exception ex)
        {
            if (window.IsLoaded)
                MessageBox.Show(window, "Could not open the local database.\n\n" + ex.Message,
                    "Startup error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }
        if (!window.IsLoaded) return;

        // A saved match from last time? Offer to restore it, then start saving again.
        var matchState = Provider.GetRequiredService<MatchStateService>();
#if CLIENT
        var autoSave = Provider.GetRequiredService<AutoSaveService>();
        var saved = autoSave.Load();
        if (saved != null && saved.HasRosterDraft())
        {
            await window.Intro.Finished;
            if (!window.IsLoaded) return;
            var answer = MessageBox.Show(window,
                (autoSave.LoadedBackup ? "The latest save is unavailable. The previous save contains:" : "A saved match was found:") +
                "\n\n" + saved.Summary() + "\n\nRestore it?",
                "Restore match", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (answer == MessageBoxResult.Yes) matchState.Replace(saved);
        }
        else if (autoSave.LoadWarning != null)
        {
            await window.Intro.Finished;
            if (!window.IsLoaded) return;
            MessageBox.Show(window, autoSave.LoadWarning + "\n\nStarting without a restored match.",
                "Match recovery", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        autoSave.Start();
        Provider.GetRequiredService<LiveStatService>().Start();
        _autosaveStarted = true;

#endif

        // Start the overlay server and the OBS connection
        var settings = Provider.GetRequiredService<SettingsService>();
        var director = Provider.GetRequiredService<OverlayDirector>();
        var overlays = Provider.GetRequiredService<OverlayService>();
        var server = Provider.GetRequiredService<WebServerHost>();

        // What the web server needs from the app: saved designs, sample data and the hero list (for the editor)
        server.DesignProvider = key => overlays.GetDesignJson(key);
#if !CLIENT
        var heroes = Provider.GetRequiredService<HeroService>();
        server.SampleDataProvider = () => OverlaySampleData.Create(matchState.State);
        server.HeroListProvider = () => heroes.GetAll().Select(h => new
        {
            id = h.Id,
            name = h.Name,
            role = h.Role.ToString(),
            icon = HeroUrl(h.IconFile),
            splash = HeroUrl(h.SplashFile),
            full = HeroUrl(h.FullBodyFile)
        }).ToList();
        server.UsedAssetsProvider = overlays.GetUsedAssets;
#endif

        _serverStart = Task.Run(() => server.StartAsync(settings.Current.ServerPort, director.GetSnapshot));
        Provider.GetRequiredService<ObsService>().Start();

        await Task.WhenAll(_serverStart, window.Intro.Finished);
        if (!window.IsLoaded) return;
        var navigator = Provider.GetRequiredService<Navigator>();
#if CLIENT
        navigator.Navigate<PackLibraryViewModel>();
#else
        navigator.Navigate<DesignListViewModel>();
#endif

        // Hotkeys listen to this window's keyboard
        Provider.GetRequiredService<HotkeyService>().Attach(window);

        Provider.GetRequiredService<MainViewModel>().IsReady = true;
        if (settings.LoadWarning != null)
            MessageBox.Show(window, settings.LoadWarning, "Controller settings", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= OnSystemAppearanceChanged;
        if (Provider != null)
        {
#if CLIENT
            Provider.GetRequiredService<LiveStatService>().Stop();
            if (_autosaveStarted)
            {
                try
                {
                    var autosave = Provider.GetRequiredService<AutoSaveService>();
                    autosave.Stop();
                    autosave.SaveNow();
                }
                catch { }
            }
#endif
            try { Task.Run(async () => { await _serverStart; await Provider.GetRequiredService<WebServerHost>().StopAsync(); }).Wait(TimeSpan.FromSeconds(3)); }
            catch { }
            try { Provider.GetRequiredService<ObsService>().Stop(); }
            catch { }
        }
        base.OnExit(e);
    }
}
