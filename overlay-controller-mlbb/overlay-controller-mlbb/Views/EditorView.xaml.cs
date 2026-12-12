using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Wpf;
using MlbbOverlay.Services;
using MlbbOverlay.ViewModels;

namespace MlbbOverlay.Views;

public partial class EditorView : UserControl, IEditorBridge
{
    private bool _started;

    public EditorView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_started || DataContext is not EditorViewModel viewModel) return;
        _started = true;
        viewModel.Bridge = this;

        try
        {
            // WebView2 keeps its files in %AppData%\MlbbOverlay\webview2
            Browser.CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = Path.Combine(AppPaths.Root, "webview2")
            };
            await Browser.EnsureCoreWebView2Async();
            if (!IsLoaded) return;
            Browser.CoreWebView2.WebMessageReceived += (_, args) =>
            {
                if (Uri.TryCreate(args.Source, UriKind.Absolute, out var source) && source == new Uri(viewModel.EditorUrl)
                    && args.WebMessageAsJson == "\"save\""
                    && viewModel.SaveCommand.CanExecute(null))
                    viewModel.SaveCommand.Execute(null);
            };
            Browser.NavigationCompleted += (_, result) =>
            {
                if (!IsLoaded) return;
                if (result.IsSuccess)
                {
                    Browser.Visibility = Visibility.Visible;
                    Loading.Visibility = Visibility.Collapsed;
                }
                else Loading.Text = $"Could not open the editor ({result.WebErrorStatus}). Check Connections and reopen this design.";
            };
            Browser.CoreWebView2.Navigate(viewModel.EditorUrl);
        }
        catch (Exception ex)
        {
            Loading.Text = "The editor could not start: " + ex.Message + " (is the WebView2 Runtime installed?)";
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is EditorViewModel viewModel) viewModel.Bridge = null;
        Browser.Dispose();
    }

    // ---- IEditorBridge: talk to the editor page ----

    public async Task<string?> GetDesignJsonAsync()
    {
        if (Browser.CoreWebView2 == null) return null;

        var raw = await Browser.CoreWebView2.ExecuteScriptAsync(
            "(() => { const design = window.editor?.getDesign(); return design ? JSON.stringify(design) : null; })()");

        // The answer is a JSON string that contains our JSON text
        return string.IsNullOrEmpty(raw) || raw == "null" ? null : JsonSerializer.Deserialize<string>(raw);
    }

    public async Task<bool> IsDirtyAsync()
    {
        if (Browser.CoreWebView2 == null) return false;
        var raw = await Browser.CoreWebView2.ExecuteScriptAsync("window.editor ? window.editor.isDirty() : false");
        return raw == "true";
    }

    public async Task<bool> MarkCleanAsync(string savedJson)
    {
        if (Browser.CoreWebView2 == null) return false;
        var result = await Browser.CoreWebView2.ExecuteScriptAsync(
            $"window.editor?.markClean({JsonSerializer.Serialize(savedJson)})");
        return result == "true";
    }
}
