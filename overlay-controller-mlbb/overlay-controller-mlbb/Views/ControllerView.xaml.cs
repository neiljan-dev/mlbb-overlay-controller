using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MlbbOverlay.Services;

namespace MlbbOverlay.Views;

public partial class ControllerView : UserControl
{
    private static readonly TimeSpan PreviewInterval = TimeSpan.FromMilliseconds(250);
    private readonly DispatcherTimer _previewTimer = new(DispatcherPriority.Background) { Interval = PreviewInterval };
    private bool _capturingProgram;
    private int _previewSession;
    private long _lastProgramFrame;

    public ControllerView()
    {
        InitializeComponent();
#if CLIENT
        ObserverButton.Visibility = Visibility.Visible;
#endif
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => (DataContext as ViewModels.ControllerViewModel)?.RefreshSourceStatus();
        Loaded += (_, _) => timer.Start();
        Unloaded += (_, _) => timer.Stop();
        _previewTimer.Tick += RefreshProgramPreview;
        ProgramPreview.IsVisibleChanged += (_, _) => UpdatePreviewPolling();
        Loaded += (_, _) => UpdatePreviewPolling();
        Unloaded += (_, _) => StopPreviewPolling();
        SizeChanged += (_, _) => UpdatePanels();
        DraftTab.Checked += (_, _) => UpdatePanels();
        ActionsTab.Checked += (_, _) => UpdatePanels();
    }

    private void UpdatePreviewPolling()
    {
        if (IsLoaded && ProgramPreview.IsVisible) _previewTimer.Start();
        else StopPreviewPolling();
    }

    private void StopPreviewPolling()
    {
        _previewTimer.Stop();
        _previewTimer.Interval = PreviewInterval;
        _previewSession++;
        ShowProgramStatus("Waiting for OBS preview…");
    }

    private async void RefreshProgramPreview(object? sender, EventArgs e)
    {
        if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        var obs = App.Provider?.GetService<ObsService>();
        if (obs is not { Status: ObsStatus.Connected })
        {
            ShowProgramStatus("Connect to OBS in Connections to see the program scene.");
            return;
        }

        if (ProgramImage.Source != null && Stopwatch.GetElapsedTime(_lastProgramFrame) >= TimeSpan.FromSeconds(2))
            ShowProgramStatus("Waiting for an updated OBS frame…");

        if (_capturingProgram) return;
        _capturingProgram = true;
        var session = _previewSession;
        try
        {
            var preview = await obs.CaptureProgramPreviewAsync();
            if (session != _previewSession) return;
            if (preview is not { } frame || obs.Status != ObsStatus.Connected)
            {
                ShowProgramStatus("Waiting for OBS preview…");
                return;
            }

            _lastProgramFrame = Stopwatch.GetTimestamp();
            ProgramImage.Source = frame.Image;
            ProgramLabel.Text = $"OBS Program · {frame.SceneName}";
            ProgramStatus.Visibility = Visibility.Collapsed;
            _previewTimer.Interval = PreviewInterval;
        }
        catch (Exception)
        {
            if (session != _previewSession) return;
            ShowProgramStatus("OBS preview unavailable. Retrying…");
            _previewTimer.Interval = TimeSpan.FromSeconds(1);
        }
        finally
        {
            _capturingProgram = false;
        }
    }

    private void ShowProgramStatus(string message)
    {
        ProgramImage.Source = null;
        ProgramLabel.Text = "OBS Program";
        ProgramStatus.Text = message;
        ProgramStatus.Visibility = Visibility.Visible;
    }

    private void OpenObserver(object sender, RoutedEventArgs e)
    {
#if CLIENT
        if (Application.Current.Windows.OfType<ObserverReviewWindow>().FirstOrDefault() is { } open)
        {
            open.Activate();
            return;
        }
        if (App.Provider?.GetService(typeof(Services.LiveStatService)) is Services.LiveStatService stats)
            new ObserverReviewWindow(stats) { Owner = Window.GetWindow(this) }.Show();
#endif
    }

    private void UpdatePanels()
    {
        bool compact = ActualWidth < 1000;
        CompactBar.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        DraftPanel.Visibility = !compact || DraftTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ActionPanel.Visibility = !compact || ActionsTab.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(ActionPanel, compact ? 0 : 2);
        Grid.SetColumnSpan(ActionPanel, compact ? 3 : 1);
        Grid.SetColumnSpan(DraftPanel, compact ? 3 : 1);
    }
}
