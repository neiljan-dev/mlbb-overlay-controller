using System.IO;
using System.Text.Json;
using MlbbOverlay.Models;
using MlbbOverlay.ViewModels;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using MlbbOverlay.Services;

namespace MlbbOverlay.Views;

public partial class BracketView : UserControl
{
    public BracketView()
    {
        InitializeComponent();
        Loaded += Open;
        Unloaded += (_, _) => Browser.Dispose();
    }

    private bool _openingFixture;

    private async void Receive(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (args.Source != "https://tournament.example/index.html" || DataContext is not BracketViewModel model) return;
        try
        {
            using var message = JsonDocument.Parse(args.WebMessageAsJson);
            var data = message.RootElement;
            switch (data.GetProperty("action").GetString())
            {
                case "ready":
                    Browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { series = model.CompletedSeries },
                        new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                    break;
                case "open":
                    if (_openingFixture) break;
                    _openingFixture = true;
                    try
                    {
                        var fixture = data.GetProperty("fixture").Deserialize<BracketFixture>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
                        if (fixture != null && Enum.TryParse<SeriesFormat>(data.GetProperty("format").GetString(), out var format) && Enum.IsDefined(format))
                            await model.OpenFixtureAsync(fixture, format, data.GetProperty("next").GetString());
                    }
                    finally { _openingFixture = false; }
                    break;
                case "published":
                    model.RecordPublished(data.GetProperty("bracketId").GetString() ?? "",
                        data.GetProperty("key").GetString() ?? "", data.GetProperty("next").GetString());
                    break;
            }
        }
        catch (Exception ex)
        {
            if (IsLoaded) Browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { error = ex.Message }));
        }
    }

    private async void Open(object sender, RoutedEventArgs args)
    {
        Loaded -= Open;
        try
        {
            Browser.CreationProperties = new CoreWebView2CreationProperties
            {
                UserDataFolder = Path.Combine(AppPaths.Root, "webview2")
            };
            await Browser.EnsureCoreWebView2Async();
            if (!IsLoaded) return;
            Browser.CoreWebView2.SetVirtualHostNameToFolderMapping("tournament.example",
                Path.Combine(AppPaths.WebRoot, "tournament"), CoreWebView2HostResourceAccessKind.Deny);
            Browser.NavigationCompleted += (_, result) =>
            {
                if (result.IsSuccess) Browser.Visibility = Visibility.Visible;
                else Status.Text = $"Could not open the bracket ({result.WebErrorStatus}).";
            };
            Browser.CoreWebView2.WebMessageReceived += Receive;
            Browser.CoreWebView2.Navigate("https://tournament.example/index.html");
        }
        catch (Exception ex) { Status.Text = "Could not open the bracket: " + ex.Message; }
    }
}
