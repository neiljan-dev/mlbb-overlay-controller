using System.IO;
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
            Browser.CoreWebView2.Navigate("https://tournament.example/index.html");
        }
        catch (Exception ex) { Status.Text = "Could not open the bracket: " + ex.Message; }
    }
}
