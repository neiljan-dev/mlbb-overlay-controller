using System.Windows;
using System.Windows.Media;

namespace MlbbOverlay.Views;

public class IconFramePreview : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = Register(nameof(Source), typeof(ImageSource), null);
    public static readonly DependencyProperty HorizontalProperty = Register(nameof(Horizontal), typeof(double), 50d);
    public static readonly DependencyProperty VerticalProperty = Register(nameof(Vertical), typeof(double), 50d);
    public static readonly DependencyProperty ZoomProperty = Register(nameof(Zoom), typeof(double), 1d);
    public static readonly DependencyProperty FitProperty = Register(nameof(Fit), typeof(bool), false);
    private static DependencyProperty Register(string name, Type type, object? initial) =>
        DependencyProperty.Register(name, type, typeof(IconFramePreview), new FrameworkPropertyMetadata(initial, FrameworkPropertyMetadataOptions.AffectsRender));
    public ImageSource? Source { get => (ImageSource?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public double Horizontal { get => (double)GetValue(HorizontalProperty); set => SetValue(HorizontalProperty, value); }
    public double Vertical { get => (double)GetValue(VerticalProperty); set => SetValue(VerticalProperty, value); }
    public double Zoom { get => (double)GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public bool Fit { get => (bool)GetValue(FitProperty); set => SetValue(FitProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Source is not { Width: > 0, Height: > 0 } image) return;
        var sx = ActualWidth / image.Width;
        var sy = ActualHeight / image.Height;
        var scale = (Fit ? Math.Min(sx, sy) : Math.Max(sx, sy)) * Zoom;
        var w = image.Width * scale;
        var h = image.Height * scale;
        dc.DrawImage(image, new Rect((ActualWidth - w) * Horizontal / 100,
            (ActualHeight - h) * Vertical / 100, w, h));
    }
}
