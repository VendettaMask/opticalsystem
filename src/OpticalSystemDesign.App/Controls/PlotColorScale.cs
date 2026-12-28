using Avalonia;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Controls;

internal sealed class PlotColorScale(string title, string unit, IEnumerable<(double Fraction, string Value)> values,
    IBrush ink, IBrush ticks, bool verticalTitle = false)
{
    private readonly FormattedText _title = DisplayTypography.AxisText(title, ink);
    private readonly FormattedText _unit = DisplayTypography.AxisText(unit, ink);
    private readonly (double Fraction, FormattedText Text)[] _ticks = values
        .Select(v => (v.Fraction, DisplayTypography.AxisText(v.Value, ticks))).ToArray();

    private double HalfTick => _ticks.Length == 0 ? 0 : _ticks.Max(t => t.Text.Height) / 2;
    private double TickWidth => _ticks.Length == 0 ? 0 : _ticks.Max(t => t.Text.Width);
    internal double Margin(double barWidth, double availableWidth)
    {
        var gap = barWidth + 16;
        if (verticalTitle) return 16 + gap + TickWidth + _title.Height;
        _title.MaxTextWidth = Math.Max(1, availableWidth - 16);
        _unit.MaxTextWidth = Math.Max(1, availableWidth - 16);
        return 16 + Math.Max(gap + TickWidth, Math.Max(_title.Width, _unit.Width));
    }

    internal Rect Bar(Rect area, double width)
    {
        var top = area.Top + HalfTick + (verticalTitle || string.IsNullOrEmpty(title) ? 0 : _title.Height + 5);
        var bottom = area.Bottom - HalfTick - (string.IsNullOrEmpty(unit) ? 0 : _unit.Height + 5);
        return new Rect(area.Left + 12, top, width, Math.Max(1, bottom - top));
    }

    internal void Draw(DrawingContext context, Rect bar, double right, Action<double, double>? drawContour = null)
    {
        double Left(FormattedText text) => Math.Clamp(bar.Center.X + (TickWidth + 6 - text.Width) / 2,
            bar.Left - 8, Math.Max(bar.Left - 8, right - text.Width - 2));
        if (verticalTitle)
        {
            var center = new Point(bar.Right + TickWidth + 12 + _title.Height / 2, bar.Center.Y);
            using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2, center)))
                context.DrawText(_title, new Point(center.X - _title.Width / 2, center.Y - _title.Height / 2));
        }
        else if (!string.IsNullOrEmpty(title))
            context.DrawText(_title, new Point(Left(_title), bar.Top - HalfTick - _title.Height - 5));
        if (!string.IsNullOrEmpty(unit))
            context.DrawText(_unit, new Point(Left(_unit), bar.Bottom + HalfTick + 5));
        var occupied = new List<Rect>();
        foreach (var (fraction, label) in _ticks.OrderByDescending(t => Math.Abs(t.Fraction - .5)))
        {
            var y = bar.Bottom - fraction * bar.Height;
            drawContour?.Invoke(fraction, y);
            var bounds = new Rect(bar.Right + (drawContour is null ? 6 : 13), y - label.Height / 2, label.Width, label.Height);
            if (occupied.Any(other => other.Inflate(2).Intersects(bounds))) continue;
            occupied.Add(bounds);
            context.DrawText(label, bounds.TopLeft);
        }
    }
}
