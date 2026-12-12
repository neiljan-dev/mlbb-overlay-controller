using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MlbbOverlay.ViewModels;

namespace MlbbOverlay.Views;

public partial class HeroEditView : UserControl
{
    public HeroEditView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Drawer.Visibility = Visibility.Collapsed;
            Frame.Content = null;
        };
    }

    private void OpenBan(object sender, RoutedEventArgs e) => OpenFrame(false);
    private void OpenSplash(object sender, RoutedEventArgs e) => OpenFrame(true);
    private void CloseDrawer(object sender, RoutedEventArgs e) => Drawer.Visibility = Visibility.Collapsed;

    private void OpenFrame(bool splash)
    {
        if (DataContext is not HeroEditViewModel editor) return;
        Frame.Content = splash ? editor.SplashFrame : editor.BanFrame;
        Frame.Tag = splash ? 138d : 96d;
        FrameTitle.Text = splash ? "Pick splash framing" : "Ban icon framing";
        Drawer.Visibility = Visibility.Visible;
        Drawer.RenderTransform.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(160)));
    }
}
