using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace MonoDrop;

/// <summary>Layered interference field. Geometry is built once; only transforms animate.</summary>
public sealed class WaveBackdrop : System.Windows.Controls.Grid
{
    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.Register(
        nameof(IsAnimated), typeof(bool), typeof(WaveBackdrop),
        new PropertyMetadata(true, (d, _) => ((WaveBackdrop)d).UpdateMotion()));

    private readonly Path[] _layers;
    private Window? _window;

    public bool IsAnimated
    {
        get => (bool)GetValue(IsAnimatedProperty);
        set => SetValue(IsAnimatedProperty, value);
    }

    public WaveBackdrop()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _layers = [CreateLayer(0, .12), CreateLayer(1, .07), CreateLayer(2, .035)];
        foreach (var layer in _layers) Children.Add(layer);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += (_, _) => UpdateMotion();
    }

    private static Path CreateLayer(int layer, double opacity)
    {
        var group = new GeometryGroup();
        for (var i = 0; i < 22; i++)
        {
            var baseY = 45 + i * 30;
            var spread = (i - 10.5) * .6;
            var phase = layer * 14;
            var curve = new StreamGeometry();
            using (var context = curve.Open())
            {
                context.BeginFigure(new Point(-80, baseY + phase), false, false);
                context.BezierTo(new Point(180, baseY - 78 + spread), new Point(270, baseY - 66 - spread),
                    new Point(390, baseY + 28), true, false);
                context.BezierTo(new Point(510, baseY + 118 - spread), new Point(620, baseY + 102 + spread),
                    new Point(730, baseY - 18), true, false);
                context.BezierTo(new Point(850, baseY - 104 + spread), new Point(930, baseY - 76),
                    new Point(1110, baseY + 45 + phase / 2), true, false);
            }
            curve.Freeze();
            group.Children.Add(curve);
        }
        group.Freeze();
        var brush = new SolidColorBrush(Color.FromRgb(220, 220, 220));
        brush.Freeze();
        return new Path
        {
            Data = group,
            Stroke = brush,
            StrokeThickness = .52,
            Opacity = opacity,
            Stretch = Stretch.Fill,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            RenderTransform = new TranslateTransform(),
            SnapsToDevicePixels = false
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _window = Window.GetWindow(this);
        if (_window is not null) _window.StateChanged += WindowStateChanged;
        UpdateMotion();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_window is not null) _window.StateChanged -= WindowStateChanged;
        _window = null;
        StopMotion();
    }

    private void WindowStateChanged(object? sender, EventArgs e) => UpdateMotion();

    public void UpdateMotion()
    {
        var active = IsLoaded && IsVisible && IsAnimated && SystemParameters.ClientAreaAnimation &&
                     _window?.WindowState != WindowState.Minimized;
        if (!active) { StopMotion(); return; }
        for (var i = 0; i < _layers.Length; i++)
        {
            var animation = new DoubleAnimation
            {
                From = i == 1 ? 15 : -18,
                To = i == 1 ? -20 : 23,
                Duration = TimeSpan.FromSeconds(16 + i * 7),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            ((TranslateTransform)_layers[i].RenderTransform).BeginAnimation(TranslateTransform.XProperty, animation);
        }
    }

    private void StopMotion()
    {
        foreach (var layer in _layers)
            ((TranslateTransform)layer.RenderTransform).BeginAnimation(TranslateTransform.XProperty, null);
    }
}
