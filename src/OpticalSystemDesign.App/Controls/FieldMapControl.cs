using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.ViewModels;
using T = OpticalSystemDesign.App.Services.ThemeResourceBindings;

namespace OpticalSystemDesign.App.Controls;

internal sealed class FieldMapControl : Control
{
    private IReadOnlyList<FieldEditorRow> _fields = [];
    private string _x = "", _y = "";
    private int _selected = -1;
    private readonly List<Point> _points = [];
    internal event Action<int>? Selected;

    internal FieldMapControl()
    {
        ClipToBounds = true;
        DisplayTypography.TrackAnalysisAxes(this);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    internal void SetFields(IReadOnlyList<FieldEditorRow> rows, string x, string y)
    {
        _fields = rows;
        _x = x;
        _y = y;
        _points.Clear();
        InvalidateVisual();
    }

    internal void Select(int index)
    {
        _selected = index;
        InvalidateVisual();
    }

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Transparent;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        _points.Clear();
        var size = Bounds.Size;
        var paper = Brush(T.PlotBackground);
        context.FillRectangle(paper, new Rect(size));
        if (size.Width < 120 || size.Height < 100 || _fields.Count == 0) return;
        var text = Brush(T.PlotText);
        var tick = Brush(T.PlotTick);
        var accent = Brush(T.TextAccent);
        var grid = new Pen(Brush(T.PlotGrid), 1, new DashStyle([2, 4], 0));
        var axis = new Pen(Brush(T.PlotZeroLine), 1);
        var maxX = _fields.Max(p => Math.Abs(p.X));
        var maxY = _fields.Max(p => Math.Abs(p.Y));
        var plot = new Rect(0, 14, size.Width - 16, size.Height - 14);
        // Use the same scale on both axes. Measure the labels before fixing the
        // scale so the origin stays centered even for a single on-axis field.
        double Scale() => maxX == 0 && maxY == 0 ? Math.Max(plot.Width, plot.Height) / 2 :
            .42 / Math.Max(maxX / plot.Width, maxY / plot.Height);
        var labels = new PlotAxisLabels(_x, _y, text, tick);
        var scale = Scale();
        if (!double.IsFinite(scale) || scale <= 0) return;
        var step = NiceStep(Math.Max(45, DisplayTypography.AnalysisAxisFontSize * 2.8) / scale);
        if (!double.IsFinite(step) || step <= 0) return;
        labels.AddX(0, "0");
        // A fractional tick such as -0.5 may be wider than the endpoint -1.
        // Re-measure after reserving space for the titles and scaling both axes.
        var measured = 0;
        for (var pass = 0; pass < 3; pass++)
        {
            var limit = (int)Math.Floor(plot.Height / (2 * scale * step));
            for (; measured <= limit; measured++) labels.AddY(0, Format(-measured * step));
            var fitted = labels.Fit(plot, size, 0, 4, false);
            if (fitted.Width < 40 || fitted.Height < 40) return;
            if (fitted == plot) break;
            plot = fitted;
            scale = Scale();
        }
        labels = new PlotAxisLabels(_x, _y, text, tick);
        var center = plot.Center;
        var spacing = step * scale;
        var nx = (int)Math.Floor(plot.Width / (2 * spacing));
        var ny = (int)Math.Floor(plot.Height / (2 * spacing));
        for (var i = -nx; i <= nx; i++)
        {
            var x = center.X + i * spacing;
            labels.AddX((x - plot.Left) / plot.Width, Format(i * step));
            context.DrawLine(i == 0 ? axis : grid, new(x, plot.Top), new(x, plot.Bottom));
        }
        for (var i = -ny; i <= ny; i++)
        {
            var y = center.Y - i * spacing;
            labels.AddY((plot.Bottom - y) / plot.Height, Format(i * step));
            context.DrawLine(i == 0 ? axis : grid, new(plot.Left, y), new(plot.Right, y));
        }
        context.DrawRectangle(null, new Pen(Brush(T.PlotAxis), 1), plot);
        labels.WrapTitles(plot.Width, plot.Height);
        labels.Draw(context, plot, size.Width, 0);

        foreach (var field in _fields) _points.Add(new(center.X + field.X * scale, center.Y - field.Y * scale));
        var ink = new Pen(accent, 2);
        foreach (var p in _points) context.DrawEllipse(paper, ink, p, 4, 4);
        if (_selected >= 0 && _selected < _points.Count)
        {
            var point = _points[_selected];
            context.DrawEllipse(null, ink, point, 9, 9);
            context.DrawEllipse(accent, null, point, 5, 5);
        }
        // Prefer the selected field's number if multiple points coincide.
        var occupied = _points.Select(p => new Rect(p.X - 10, p.Y - 10, 20, 20)).ToList();
        foreach (var index in Enumerable.Range(0, _points.Count).OrderByDescending(i => i == _selected))
        {
            var p = _points[index];
            var label = new FormattedText((index + 1).ToString(CultureInfo.InvariantCulture),
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, DisplayTypography.Typeface(FontWeight.SemiBold),
                DisplayTypography.Body, index == _selected ? accent : text);
            var left = p.X + 14 + label.Width < plot.Right ? p.X + 14 : p.X - 14 - label.Width;
            var top = p.Y - label.Height - 4 >= plot.Top ? p.Y - label.Height - 4 : p.Y + 4;
            var box = new Rect(left, top, label.Width, label.Height);
            if (!plot.Contains(box) || occupied.Any(other => other.Intersects(box))) continue;
            occupied.Add(box);
            context.FillRectangle(paper, box);
            context.DrawText(label, box.TopLeft);
        }
    }

    private static string Format(double value) => value == 0 ? "0" : value.ToString("G5", CultureInfo.CurrentCulture);

    private static double NiceStep(double minimum)
    {
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(minimum)));
        return magnitude * ((minimum / magnitude) switch { <= 1 => 1, <= 2 => 2, <= 5 => 5, _ => 10 });
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var point = e.GetPosition(this);
        var index = Hit(point);
        if (index < 0) return;
        Selected?.Invoke(index);
        e.Handled = true;
    }

    internal int Hit(Point point)
    {
        var distanceSquared = 14d * 14;
        var result = -1;
        for (var offset = 1; offset <= _points.Count; offset++)
        {
            var index = (_selected + offset) % _points.Count;
            var delta = _points[index] - point;
            var candidate = delta.X * delta.X + delta.Y * delta.Y;
            if (candidate >= distanceSquared) continue;
            result = index;
            distanceSquared = candidate;
        }
        return result;
    }
}
