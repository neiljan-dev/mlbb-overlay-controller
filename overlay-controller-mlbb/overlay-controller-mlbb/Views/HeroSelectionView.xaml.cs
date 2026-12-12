using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Threading;
using MlbbOverlay.ViewModels;

namespace MlbbOverlay.Views;

public partial class HeroSelectionView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private HeroSelectionViewModel? _model;

    public HeroSelectionView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => RefreshClock();
        Loaded += (_, _) => Observe(DataContext as HeroSelectionViewModel);
        Unloaded += (_, _) => Observe(null);
        DataContextChanged += (_, args) =>
        {
            if (IsLoaded) Observe(args.NewValue as HeroSelectionViewModel);
        };
    }

    private void Observe(HeroSelectionViewModel? model)
    {
        if (_model != null) _model.PropertyChanged -= OnTurnChanged;
        _model = model;
        if (_model != null) _model.PropertyChanged += OnTurnChanged;
        RefreshClock();
    }

    private void OnTurnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(HeroSelectionViewModel.TurnStatus)) return;
        if (Dispatcher.CheckAccess()) RefreshClock();
        else Dispatcher.InvokeAsync(RefreshClock);
    }

    private void RefreshClock()
    {
        var seconds = _model?.ClockSeconds;
        var text = seconds.HasValue ? $"{seconds.Value / 60:00}:{seconds.Value % 60:00}" : "";
        if (TurnClock.Text != text) TurnClock.Text = text;
        _timer.IsEnabled = seconds > 0 && _model!.ClockRunning;
    }
}
