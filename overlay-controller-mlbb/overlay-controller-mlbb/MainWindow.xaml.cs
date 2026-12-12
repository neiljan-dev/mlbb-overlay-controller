using System.ComponentModel;
using System.Windows;
using MlbbOverlay.ViewModels;
using MlbbOverlay.Services;

namespace MlbbOverlay;

public partial class MainWindow : Window
{
    private readonly MainViewModel _model;
    private readonly SettingsService _settings;
#if !CLIENT
    private bool _checkingClose;
#endif
    private bool _closeApproved;
    private bool _wasMaximized;

    public MainWindow(MainViewModel viewModel, SettingsService settings)
    {
        InitializeComponent();
#if CLIENT
        Title = "MLBB Overlay Controller · Client";
#else
        Title = "MLBB Design x Animation · Admin";
        AutosaveStatus.Visibility = Visibility.Collapsed;
#endif
        _model = viewModel;
        DataContext = viewModel;
        _settings = settings;
        var saved = settings.Current;
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Clamp(saved.WindowWidth > 0 ? saved.WindowWidth : Width, MinWidth, area.Width);
        Height = Math.Clamp(saved.WindowHeight > 0 ? saved.WindowHeight : Height, MinHeight, area.Height);
        _wasMaximized = saved.WindowMaximized;
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized) _wasMaximized = WindowState == WindowState.Maximized;
        };
        if (saved.WindowMaximized) WindowState = WindowState.Maximized;
    }

#if CLIENT
    protected override void OnClosing(CancelEventArgs e)
#else
    protected override async void OnClosing(CancelEventArgs e)
#endif
    {
        base.OnClosing(e);
        if (e.Cancel || _closeApproved || !_model.IsReady) return;
        var screen = _model.Navigator.CurrentViewModel;
        if (screen is DatabaseViewModel { IsBusy: true } or PackImportViewModel { IsBusy: true })
        {
            e.Cancel = true;
            MessageBox.Show(this, "A file operation is in progress. Close the controller after it finishes.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
#if !CLIENT
        if (screen is EditorViewModel editor)
        {
            e.Cancel = true;
            if (_checkingClose) return;
            _checkingClose = true;
            IsEnabled = false;
            try
            {
                await Task.Yield(); // Finish the current Closing event before asking WPF to close again.
                if (!await editor.CanLeaveAsync()) return;
            }
            finally
            {
                IsEnabled = true;
                _checkingClose = false;
            }
        }
#else
        if (screen is TeamSetupViewModel setup) setup.KeepDraft();
        _model.AutoSave.SaveNow();
        if (_model.AutoSave.SaveError is string error &&
            MessageBox.Show(this, "The match could not be saved. Close anyway?\n\n" + error,
                "Match autosave", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
#endif
        SaveWindowSize();
        if (e.Cancel)
        {
            _closeApproved = true;
            Close();
        }
    }

    private void SaveWindowSize()
    {
        var bounds = RestoreBounds;
        if (bounds.IsEmpty || _settings.LoadWarning != null) return;
        var saved = _settings.Current;
        var next = saved with
        {
            WindowWidth = Math.Round(bounds.Width), WindowHeight = Math.Round(bounds.Height),
            WindowMaximized = _wasMaximized
        };
        if (next != saved) _settings.TrySave(next, out _);
    }
}
