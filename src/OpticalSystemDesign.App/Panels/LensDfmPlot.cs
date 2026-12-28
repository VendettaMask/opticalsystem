using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using T = OpticalSystemDesign.App.Services.ThemeResourceBindings;

namespace OpticalSystemDesign.App.Panels;

internal sealed class LensDfmPlot : Control
{
    private readonly bool _chart;
    private readonly bool _thumbnail;
    private LensDfmElementDto? _lens;
    private LensDfmPointDto? _mark;
    internal double? HighlightedRadius => _mark?.Radius;
    private double _origin;
    private double _scale;
    internal event Action<LensDfmPointDto?>? Hover;

    internal LensDfmPlot(bool chart, bool thumbnail = false)
    {
        _chart = chart;
        if (chart) DisplayTypography.TrackAnalysisAxes(this);
        _thumbnail = thumbnail;
        ClipToBounds = true;
        IsHitTestVisible = !thumbnail;
        if (!thumbnail) Cursor = new Cursor(StandardCursorType.Cross);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    internal void SetLens(LensDfmElementDto lens)
    {
        _lens = lens;
        Mark(null);
    }

    internal void Mark(LensDfmPointDto? point)
    {
        _mark = point;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_lens?.Profile.Count is not > 0 || _scale <= 0) return;
        var pos = e.GetPosition(this);
        var radius = (_chart ? pos.X - _origin : Math.Abs(pos.Y - _origin)) / _scale;
        Hover?.Invoke(_lens.Profile.MinBy(p => Math.Abs(p.Radius - radius)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover?.Invoke(null);
    }

    private IBrush Ink(string key) => this.TryFindResource(key, ActualThemeVariant, out var brush) && brush is IBrush b
        ? b : Brushes.Gray;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (_lens is not { Profile.Count: > 1 } lens || w < 2 || h < 2) return;
        if (!_thumbnail) context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        var data = lens.Profile;
        var maxR = data[^1].Radius;
        if (maxR <= 0) return;
        var accent = Ink(T.TextAccent);
        var tick = Ink(T.PlotTick);
        var dashed = new Pen(Ink(T.PlotZeroLine), 1, DashStyle.Dash);
        var selected = new Pen(accent, 1.2, DashStyle.Dash);
        var risk = lens.Checks.Any(c => c.Id is "ProcessEdge" or "AllowanceIntersection" && c.State != LensDfmState.Pass);
        var outer = risk ? Ink(T.TextWarning) : accent;
        var edge = Math.Min(maxR, lens.Diameter / 2 ?? maxR);
        var font = _chart ? DisplayTypography.AnalysisAxisFontSize : DisplayTypography.BodySmall;
        void Text(string value, double x, double y, IBrush brush, double align = 0.5)
        {
            var t = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                DisplayTypography.Typeface(), font, brush);
            context.DrawText(t, new Point(Math.Clamp(x - t.Width * align, 1, Math.Max(1, w - t.Width - 1)), y - t.Height / 2));
        }
        static string F(double v) => v.ToString("0.###", CultureInfo.CurrentCulture);
        static StreamGeometry Shape(IEnumerable<Point> points, bool closed)
        {
            var path = new StreamGeometry();
            using var sink = path.Open();
            var first = true;
            foreach (var p in points)
            {
                if (first) sink.BeginFigure(p, closed);
                else sink.LineTo(p);
                first = false;
            }
            sink.EndFigure(closed);
            return path;
        }
        if (!_chart)
        {
            var minZ = data.Min(p => Math.Min(p.FrontZ, p.BackZ));
            var maxZ = data.Max(p => Math.Max(p.FrontZ, p.BackZ));
            var margin = _thumbnail ? 1 : font * 1.45;
            _scale = Math.Min((h - 2 * margin) / (2 * maxR),
                (w - (_thumbnail ? 2 : font * 9)) / Math.Max(maxZ - minZ, 1e-9));
            if (_scale <= 0) return;
            _origin = h / 2;
            double X(double z) => w / 2 + (z - (minZ + maxZ) / 2) * _scale;
            double Y(double r) => _origin + r * _scale;
            IEnumerable<Point> Outline(double limit)
            {
                var region = data.Where(p => p.Radius <= limit).ToArray();
                foreach (var p in region.Reverse()) yield return new(X(p.FrontZ), Y(-p.Radius));
                foreach (var p in region) yield return new(X(p.FrontZ), Y(p.Radius));
                foreach (var p in region.Reverse()) yield return new(X(p.BackZ), Y(p.Radius));
                foreach (var p in region) yield return new(X(p.BackZ), Y(-p.Radius));
            }
            if (!_thumbnail && maxR > edge)
                context.DrawGeometry(null, new Pen(outer, 1.3, DashStyle.Dash), Shape(Outline(maxR), true));
            var shape = Shape(Outline(edge), true);
            using (context.PushOpacity(0.16)) context.DrawGeometry(accent, null, shape);
            context.DrawGeometry(null, new Pen(Ink(T.SceneLensEdge), _thumbnail ? 1.1 : 1.7), shape);
            if (_thumbnail) return;
            context.DrawLine(dashed, new(12, Y(0)), new(w - 12, Y(0)));
            var top = Y(-edge);
            var bottom = Y(edge);
            var dimX = X(maxZ) + font * 3.4;
            var dim = new Pen(tick, 1);
            context.DrawLine(dim, new(dimX, top), new(dimX, bottom));
            foreach (var y in new[] { top, bottom })
                context.DrawLine(dim, new(dimX - 4, y), new(dimX + 4, y));
            Text($"{(lens.Preview ? "CA " : "")}Ø{F(2 * edge)}", dimX + 6, Y(0) - font, tick, 0);
            var sideY = Y(-edge * 0.45);
            Text($"S{lens.Front}", X(minZ) - 9, sideY, tick, 1);
            Text($"S{lens.Back}", X(maxZ) + 9, sideY, tick, 0);
            if (w > 255 && bottom - top > font * 6)
            {
                var edgePoint = data.MinBy(p => Math.Abs(p.Radius - edge));
                var left = Math.Max(8, X(minZ) - 8 * font);
                var cut = new Point(X((edgePoint.FrontZ + edgePoint.BackZ) / 2), top);
                context.DrawLine(dim, new(left, top), cut);
                context.DrawEllipse(tick, null, cut, 2.2, 2.2);
                Text($"{(lens.Preview ? "t" : "ET")}  {F(edgePoint.Thickness)} mm", left, top - font * 0.8, Ink(T.PlotText), 0);
                Text($"CT  {F(lens.Center)} mm", X(minZ) - 11, Y(0) - font, Ink(T.PlotText), 1);
            }
            if (_mark is { } mark)
            {
                foreach (var sign in new[] { -1, 1 })
                {
                    var y = Y(sign * mark.Radius);
                    context.DrawLine(selected, new(12, y), new(w - 12, y));
                    context.DrawEllipse(accent, null, new(X(mark.FrontZ), y), 3, 3);
                    context.DrawEllipse(accent, null, new(X(mark.BackZ), y), 3, 3);
                }
            }
            return;
        }

        var rect = new Rect(font * 4.2, font * 1.25, w - font * 6.5, h - font * 4.85);
        if (rect.Width < 10 || rect.Height < 10) return;
        var min = data.Min(p => p.Thickness);
        var max = data.Max(p => p.Thickness);
        var range = Math.Max(max - min, Math.Max(Math.Abs(max) * 0.1, 0.001));
        var floor = min - range * 0.1;
        var ceiling = max + range * 0.1;
        _origin = rect.Left;
        _scale = rect.Width / maxR;
        double R(double r) => _origin + _scale * r;
        double V(double t) => rect.Bottom - rect.Height * (t - floor) / (ceiling - floor);
        Point P(LensDfmPointDto p) => new(R(p.Radius), V(p.Thickness));
        var grid = new Pen(Ink(T.PlotGrid), 1);
        static double Nice(double raw)
        {
            var scale = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            return scale * ((raw / scale) switch { <= 1.5 => 1, <= 3.5 => 2, <= 7.5 => 5, _ => 10 });
        }
        var dx = Nice(maxR / Math.Clamp(rect.Width / (font * 6), 2, 7));
        var dy = Nice((ceiling - floor) / Math.Clamp(rect.Height / (font * 3.5), 2, 6));
        for (var i = 0; i * dx <= maxR && i < 20; i++)
        {
            var radius = i * dx;
            context.DrawLine(grid, new(R(radius), rect.Top), new(R(radius), rect.Bottom));
            Text(F(radius), R(radius), rect.Bottom + font, tick);
        }
        for (var i = 0; i < 20; i++)
        {
            var value = (Math.Ceiling(floor / dy) + i) * dy;
            if (value > ceiling) break;
            context.DrawLine(grid, new(rect.Left, V(value)), new(rect.Right, V(value)));
            Text(F(value), rect.Left - 7, V(value), tick, 1);
        }
        var axis = new Pen(Ink(T.PlotAxis), 1);
        context.DrawLine(axis, rect.TopLeft, rect.BottomLeft);
        context.DrawLine(axis, rect.BottomLeft, rect.BottomRight);
        Text(UiLocalization.Text("半径 (mm)"), rect.Center.X, h - font, tick);
        if (maxR > edge)
        {
            using (context.PushOpacity(0.11))
                context.DrawRectangle(outer, null, new Rect(R(edge), rect.Top, rect.Right - R(edge), rect.Height));
            context.DrawLine(dashed, new(R(edge), rect.Top), new(R(edge), rect.Bottom));
        }
        var curve = data.Select(P).ToArray();
        context.DrawGeometry(null, new Pen(accent, 2), Shape(curve, false));
        if (maxR > edge)
        {
            context.DrawGeometry(null, new Pen(outer, 2.5), Shape(data.Where(p => p.Radius >= edge).Select(P), false));
            context.DrawEllipse(outer, null, curve[^1], 3.5, 3.5);
        }
        var critical = data.MinBy(p => Math.Abs(p.Radius - (lens.MinimumRadius ?? edge)));
        context.DrawEllipse(Ink(T.PlotBackground), new Pen(accent, 2), P(critical), 4, 4);
        if (_mark is { } m)
        {
            var p = P(m);
            context.DrawLine(selected, new(p.X, rect.Top), new(p.X, rect.Bottom));
            context.DrawLine(selected, new(rect.Left, p.Y), new(rect.Right, p.Y));
            context.DrawEllipse(accent, new Pen(Ink(T.PlotBackground), 1.5), p, 5, 5);
        }
    }
}
