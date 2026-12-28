using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Laboratories;

internal static class NanoInk
{
    internal static IBrush Ink(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));
    internal static LinearGradientBrush Fade(string a, string b, bool across = false) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(across ? 1 : 0, across ? 0 : 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse(a), 0), new GradientStop(Color.Parse(b), 1) }
    };
    internal static StreamGeometry Poly(DrawingContext c, IBrush? fill, IPen? edge, params Point[] points)
    {
        var path = new StreamGeometry();
        using (var p = path.Open())
        {
            p.BeginFigure(points[0], fill != null);
            for (int i = 1; i < points.Length; i++) p.LineTo(points[i]);
            p.EndFigure(true);
        }
        c.DrawGeometry(fill, edge, path);
        return path;
    }
}

internal abstract class NanoDrawing : TemplatedControl
{
    protected NanoDrawing()
    {
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        this.BindThemeResource(ForegroundProperty, ThemeResourceBindings.PlotText);
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.PlotBackground);
    }
    protected bool DarkPlot => Background is ISolidColorBrush { Color: var color }
        && .2126 * color.R + .7152 * color.G + .0722 * color.B < 128;
    protected IBrush ThemeBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush
            ? brush : Foreground ?? Brushes.Gray;

    protected void WriteAxis(DrawingContext context, string text, double x, double y, double anchor = 0)
    {
        var label = DisplayTypography.AxisText(text, ThemeBrush(ThemeResourceBindings.PlotText));
        context.DrawText(label, new Point(Math.Clamp(x - label.Width * anchor, 1, Math.Max(1, Bounds.Width - label.Width - 1)),
            Math.Clamp(y - label.Height / 2, 1, Math.Max(1, Bounds.Height - label.Height - 1))));
    }

    protected void Write(DrawingContext c, string text, double x, double y, double size = 13,
        double anchor = 0, IBrush? brush = null, bool bold = false)
    {
        var f = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyle, bold ? FontWeight.SemiBold : FontWeight.Normal),
            DisplayTypography.Scale(size), brush ?? Foreground ?? Brushes.Black);
        c.DrawText(f, new Point(x - f.Width * anchor, y - f.Height * .5));
    }
}
