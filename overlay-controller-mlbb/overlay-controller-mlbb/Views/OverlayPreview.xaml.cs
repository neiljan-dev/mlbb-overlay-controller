using System.IO;
using System.Text.Json;
using MlbbOverlay.Models;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Wpf;
using MlbbOverlay.Services;

namespace MlbbOverlay.Views;

public partial class OverlayPreview : UserControl
{
    public static readonly DependencyProperty OverlayKeyProperty = DependencyProperty.Register(nameof(OverlayKey),
        typeof(string), typeof(OverlayPreview), new PropertyMetadata(null, (d, _) => ((OverlayPreview)d).ShowDesign()));

    public string? OverlayKey { get => (string?)GetValue(OverlayKeyProperty); set => SetValue(OverlayKeyProperty, value); }
    public static readonly DependencyProperty GraphicProperty = DependencyProperty.Register(nameof(Graphic),
        typeof(ShowMessage), typeof(OverlayPreview), new PropertyMetadata(null, (d, _) => ((OverlayPreview)d).ShowDesign()));
    public ShowMessage? Graphic { get => (ShowMessage?)GetValue(GraphicProperty); set => SetValue(GraphicProperty, value); }

    public static readonly DependencyProperty ScenarioProperty = DependencyProperty.Register(nameof(Scenario),
        typeof(string), typeof(OverlayPreview), new PropertyMetadata(null, (d, _) => ((OverlayPreview)d).ShowDesign()));
    public string? Scenario { get => (string?)GetValue(ScenarioProperty); set => SetValue(ScenarioProperty, value); }
    public bool MirrorOutput { get; set; }
    public bool FixedHeight { get; set; }
    private string? _lastMessage;
    private bool _started;
    private bool _documentReady;
    private Uri? _page;

    public OverlayPreview()
    {
        InitializeComponent();
        Loaded += Start;
        Unloaded += (_, _) => { _page = null; Browser.Dispose(); };
    }

    private void FitFrame(object sender, SizeChangedEventArgs e)
    {
        if (!FixedHeight && e.WidthChanged) Height = e.NewSize.Width * 9 / 16;
    }

    private async void Start(object sender, RoutedEventArgs e)
    {
        if (_started) return;
        _started = true;
        var server = App.Provider.GetRequiredService<WebServerHost>();
        if (!server.IsRunning) { Status.Text = "Start the overlay server to see a preview."; return; }
        try
        {
            Browser.CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = Path.Combine(AppPaths.Root, "webview2") };
            await Browser.EnsureCoreWebView2Async();
            if (!IsLoaded) return;
            var path = MirrorOutput
                ? App.Provider.GetRequiredService<OverlayDirector>().IsRehearsal ? "/overlay?mode=rehearsal" : "/overlay"
                : "/overlay/proof.html";
            _page = new Uri($"http://127.0.0.1:{server.Port}{path}");
            var core = Browser.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.NavigationStarting += (_, args) => args.Cancel = !Uri.TryCreate(args.Uri, UriKind.Absolute, out var url) || url != _page;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.NavigationCompleted += (_, args) =>
            {
                if (!IsLoaded) return;
                if (!args.IsSuccess) { Status.Text = "Preview unavailable."; return; }
                _documentReady = true;
                Browser.Visibility = Visibility.Visible;
                Status.Visibility = Visibility.Collapsed;
                ShowDesign();
            };
            core.Navigate(_page.AbsoluteUri);
        }
        catch (Exception) when (!IsLoaded) { }
        catch (Exception) { Status.Text = "Preview unavailable. Check the WebView2 Runtime."; }
    }

    private void ShowDesign()
    {
        if (MirrorOutput || !_documentReady || _page == null || Browser.CoreWebView2?.Source != _page.AbsoluteUri) return;
        var message = JsonSerializer.Serialize(new { key = Graphic?.Key ?? OverlayKey, id = Graphic?.Id, data = Graphic?.Data, scenario = Scenario });
        if (message == _lastMessage) return;
        _lastMessage = message;
        Browser.CoreWebView2.PostWebMessageAsJson(message);
    }
}