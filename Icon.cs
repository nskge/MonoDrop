using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace MonoDrop;

/// <summary>Official Lucide outlines, embedded as local SVG resources.</summary>
public sealed class Icon : FrameworkElement
{
    private static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["House"] = "house",
        ["Download"] = "download",
        ["History"] = "history",
        ["Settings"] = "settings",
        ["Link"] = "link",
        ["Link2"] = "link-2",
        ["ListMusic"] = "list-music",
        ["Search"] = "search",
        ["FolderOpen"] = "folder-open",
        ["ExternalLink"] = "external-link",
        ["List"] = "list",
        ["Music"] = "eighth-note",
        ["Video"] = "video",
        ["ChevronDown"] = "chevron-down",
        ["PanelLeftClose"] = "panel-left-close",
        ["PanelLeftOpen"] = "panel-left-open",
        ["Check"] = "check",
        ["Copy"] = "copy",
        ["Grid"] = "layout-grid",
        ["Trash2"] = "trash",
        ["RotateCcw"] = "rotate-ccw",
        ["X"] = "x",
        ["Minus"] = "minus",
        ["Maximize2"] = "maximize-2",
        ["CircleCheck"] = "circle-check",
        ["Play"] = "play",
        ["Pause"] = "pause",
        ["SkipForward"] = "skip-forward",
        ["SkipBack"] = "skip-back",
        ["Image"] = "image",
        ["AudioLines"] = "audio-lines",
        ["Loader"] = "loader-circle"
    };
    private static readonly Dictionary<string, Geometry> Cache = new(StringComparer.Ordinal);
    private static readonly object Sync = new();

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Icon),
        new FrameworkPropertyMetadata("CircleCheck", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Icon),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(
        double.IsNaN(Width) ? 20 : Width, double.IsNaN(Height) ? 20 : Height);

    protected override void OnRender(DrawingContext context)
    {
        var geometry = GeometryFor(Kind);
        var scale = Math.Min(RenderSize.Width, RenderSize.Height) / 24;
        if (scale <= 0) return;
        context.PushTransform(new TranslateTransform(
            (RenderSize.Width - 24 * scale) / 2, (RenderSize.Height - 24 * scale) / 2));
        context.PushTransform(new ScaleTransform(scale, scale));
        var pen = new Pen(Stroke, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        context.DrawGeometry(null, pen, geometry);
        context.Pop();
        context.Pop();
    }

    private static Geometry GeometryFor(string kind)
    {
        if (!Names.TryGetValue(kind, out var name)) name = "circle-check";
        lock (Sync)
        {
            if (Cache.TryGetValue(name, out var cached)) return cached;
            var uri = new Uri($"pack://application:,,,/MonoDrop;component/Assets/Icons/{name}.svg");
            using var stream = Application.GetResourceStream(uri)?.Stream
                ?? throw new InvalidOperationException($"Ícone local ausente: {name}");
            var root = XDocument.Load(stream).Root ?? throw new InvalidOperationException($"Ícone inválido: {name}");
            var group = new GeometryGroup();
            foreach (var element in root.Elements())
            {
                var value = (string attributeName) => (string?)element.Attribute(attributeName) ?? "0";
                var number = (string attributeName) => double.Parse(value(attributeName), CultureInfo.InvariantCulture);
                switch (element.Name.LocalName)
                {
                    case "path":
                        group.Children.Add(Geometry.Parse(value("d")));
                        break;
                    case "circle":
                        var radius = number("r");
                        group.Children.Add(new EllipseGeometry(new Point(number("cx"), number("cy")), radius, radius));
                        break;
                    case "rect":
                        var rx = number("rx");
                        var ry = element.Attribute("ry") is null ? rx : number("ry");
                        group.Children.Add(new RectangleGeometry(
                            new Rect(number("x"), number("y"), number("width"), number("height")), rx, ry));
                        break;
                    default:
                        throw new InvalidOperationException($"Elemento de ícone não suportado: {element.Name.LocalName}");
                }
            }
            group.Freeze();
            Cache.Add(name, group);
            return group;
        }
    }
}
