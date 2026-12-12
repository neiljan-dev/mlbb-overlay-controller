using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace MlbbOverlay.Views;

public partial class StudioIntro : UserControl
{
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Storyboard? _titles;
    public Task Finished => _finished.Task;

    public StudioIntro()
    {
        InitializeComponent();
        Loaded += Start;
        Unloaded += (_, _) => Finish();
    }

    private void Start(object sender, RoutedEventArgs e)
    {
        Loaded -= Start;
        if (!SystemParameters.ClientAreaAnimation) { Finish(); return; }
        SkipButton.Focus();
        _titles = ((Storyboard)Resources["Titles"]).Clone();
        _titles.Completed += (_, _) => Finish();
        _titles.Begin(this, true);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Finish();
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Finish();

    private void Finish()
    {
        if (!_finished.TrySetResult()) return;
        _titles?.Remove(this);
        Visibility = Visibility.Collapsed;
    }
}
