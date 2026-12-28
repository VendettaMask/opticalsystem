using Avalonia;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Controls;

// Positions are fractions of the existing data range. Only the text can be thinned.
internal sealed class PlotAxisLabels(string xTitle, string yTitle, IBrush ink, IBrush ticks)
{
    private readonly FormattedText _xTitle = DisplayTypography.AxisText(xTitle, ink);
    private readonly FormattedText _yTitle = DisplayTypography.AxisText(yTitle, ink);
    private readonly List<(double Fraction, FormattedText Text)> _x = [];
    private readonly List<(double Fraction, FormattedText Text)> _y = [];

    internal void AddX(double fraction, string value) => _x.Add((fraction, DisplayTypography.AxisText(value, ticks)));
    internal void AddY(double fraction, string value) => _y.Add((fraction, DisplayTypography.AxisText(value, ticks)));

    internal double TickHeight => _y.Count == 0 ? 0 : _y.Max(t => t.Text.Height);
    private double YTickWidth => _y.Count == 0 ? 0 : _y.Max(t => t.Text.Width) + 8;
    private double XTickTop => Math.Max(7, TickHeight / 2 + 3);
    private double TitleTop => _x.Count == 0 ? 0 : XTickTop + _x.Max(t => t.Text.Height) + 4;
    internal double LeftMargin => YTickWidth + (string.IsNullOrEmpty(yTitle) ? 0 : _yTitle.Height + 7) + 3;
    internal double BottomMargin(double offset) =>
        Math.Max(offset, TitleTop) + (string.IsNullOrEmpty(xTitle) ? 0 : _xTitle.Height) + 4;

    internal void WrapTitles(double width, double height)
    {
        _xTitle.MaxTextWidth = Math.Max(1, width);
        _yTitle.MaxTextWidth = Math.Max(1, height);
    }

    // Keep the source range and the physical aspect of equal-scale drawings.
    internal Rect Fit(Rect plot, Size size, double offset, double below, bool keepAspect)
    {
        WrapTitles(plot.Width, plot.Height);
        var left = Math.Max(plot.Left, LeftMargin);
        var top = Math.Max(plot.Top, TickHeight / 2 + 2);
        var width = Math.Max(1, plot.Right - left);
        var height = Math.Max(1, Math.Min(plot.Bottom, size.Height - below - BottomMargin(offset)) - top);
        if (!keepAspect) return new Rect(left, top, width, height);
        var scale = Math.Min(width / plot.Width, height / plot.Height);
        return new Rect(left + (width - plot.Width * scale) / 2, top + (height - plot.Height * scale) / 2,
            plot.Width * scale, plot.Height * scale);
    }

    internal void Draw(DrawingContext context, Rect plot, double width, double titleOffset,
        List<Rect>? xBounds = null, List<Rect>? yBounds = null)
    {
        xBounds ??= [];
        yBounds ??= [];
        xBounds.Clear();
        yBounds.Clear();
        foreach (var (fraction, label) in EndpointsFirst(_x))
        {
            var left = Math.Clamp(plot.Left + fraction * plot.Width - label.Width / 2, 2, Math.Max(2, width - label.Width - 2));
            DrawTick(label, new Rect(left, plot.Bottom + XTickTop, label.Width, label.Height), xBounds);
        }
        foreach (var (fraction, label) in EndpointsFirst(_y))
        {
            var top = plot.Bottom - fraction * plot.Height - label.Height / 2;
            DrawTick(label, new Rect(plot.Left - label.Width - 8, top, label.Width, label.Height), yBounds);
        }

        if (!string.IsNullOrEmpty(xTitle))
            context.DrawText(_xTitle, new Point(plot.Center.X - _xTitle.Width / 2, plot.Bottom + Math.Max(titleOffset, TitleTop)));
        if (!string.IsNullOrEmpty(yTitle))
        {
            var center = new Point(Math.Max(_yTitle.Height / 2 + 2, plot.Left - YTickWidth - 7 - _yTitle.Height / 2), plot.Center.Y);
            using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2, center)))
                context.DrawText(_yTitle, new Point(center.X - _yTitle.Width / 2, center.Y - _yTitle.Height / 2));
        }

        void DrawTick(FormattedText text, Rect bounds, List<Rect> occupied)
        {
            var gap = Math.Max(4, DisplayTypography.AnalysisAxisFontSize * .35);
            if (occupied.Any(previous => previous.Inflate(gap).Intersects(bounds))) return;
            occupied.Add(bounds);
            context.DrawText(text, bounds.TopLeft);
        }
    }

    private static IEnumerable<T> EndpointsFirst<T>(List<T> items)
    {
        if (items.Count > 0) yield return items[0];
        if (items.Count > 1) yield return items[^1];
        for (var i = 1; i < items.Count - 1; i++) yield return items[i];
    }
}
