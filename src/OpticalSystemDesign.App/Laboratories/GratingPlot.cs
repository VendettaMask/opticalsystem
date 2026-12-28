using System.Globalization;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed class GratingPlot : TemplatedControl
{
    private readonly bool _scan;
    private GratingSimulation? _data;
    private static readonly IBrush Angle = new ImmutableSolidColorBrush(Color.FromRgb(43, 132, 218));
    private static readonly IBrush Power = new ImmutableSolidColorBrush(Color.FromRgb(224, 127, 35));
    private static readonly IBrush Incident = new ImmutableSolidColorBrush(Color.FromRgb(23, 157, 146));

    internal GratingPlot(bool scan)
    {
        _scan = scan;
        if (scan) DisplayTypography.TrackAnalysisAxes(this);
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        this.BindThemeResource(ForegroundProperty, ThemeResourceBindings.PlotText);
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.PlotBackground);
    }

    internal void Display(GratingSimulation? data)
    {
        _data = data;
        InvalidateVisual();
    }

    private void Label(DrawingContext dc, string text, double x, double y, double align = 0, IBrush? color = null)
    {
        var label = _scan ? DisplayTypography.AxisText(text, color ?? Foreground ?? Brushes.Gray)
            : new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily), FontSize, color ?? Foreground ?? Brushes.Gray);
        dc.DrawText(label, new Point(Math.Clamp(x - align * label.Width, 2, Math.Max(2, Bounds.Width - label.Width - 2)),
            Math.Clamp(y - label.Height / 2, 0, Math.Max(0, Bounds.Height - label.Height))));
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        var w = Bounds.Width; var h = Bounds.Height;
        dc.DrawRectangle(Background, null, new Rect(Bounds.Size));
        if (_data is not { } data || w < 200 || h < 80) return;
        if (_scan) Sweep(dc, data, w, h);
        else
        {
            var strip = Math.Min(108, h * 0.32);
            Profile(dc, data.Design, w, strip);
            Rays(dc, data, w, strip, h - strip);
        }
    }

    private void Profile(DrawingContext dc, GratingDesign d, double w, double h)
    {
        var ink = Foreground ?? Brushes.Gray;
        var pen = new Pen(Incident, 1.4);
        var width = (w - 38) / 4;
        var f = d.DutyPercent / 100;
        var bottom = h - 11;
        double height = (h - 31) * 0.72 * d.DepthNm / (d.DepthNm + d.PeriodUm * 30);
        var baseY = bottom - Math.Max(3, h * 0.12);
        if (f == 1) baseY -= height;
        var fill = new SolidColorBrush(Color.FromArgb(55, 23, 157, 146));
        dc.DrawRectangle(fill, null, new Rect(19, baseY, w - 38, bottom - baseY));
        for (int i = 0; i < 4; i++)
        {
            double left = 19 + i * width;
            double a = left + width * (1 - f) / 2, b = a + width * f;
            dc.DrawLine(pen, new(left, baseY), new(a, baseY));
            dc.DrawLine(pen, new(b, baseY), new(left + width, baseY));
            if (f == 1 || f == 0 || height == 0)
            {
                dc.DrawLine(pen, new(a, baseY), new(b, baseY));
                continue;
            }
            dc.DrawRectangle(fill, null, new Rect(a, baseY - height, b - a, height));
            dc.DrawLine(pen, new(a, baseY), new(a, baseY - height));
            dc.DrawLine(pen, new(a, baseY - height), new(b, baseY - height));
            dc.DrawLine(pen, new(b, baseY - height), new(b, baseY));
        }
        Label(dc, Text("单元剖面示意"), 18, 14);
        Label(dc, $"d = {d.PeriodUm:G5} μm     h = {d.DepthNm:G5} nm     f = {d.DutyPercent:G4}%", w - 18, 14, 1);
        using (dc.PushOpacity(.25)) dc.DrawLine(new Pen(ink, 1), new(0, h), new(w, h));
    }

    private static void Arrow(DrawingContext dc, Point start, Point end, Pen pen)
    {
        var v = new Vector(end.X - start.X, end.Y - start.Y);
        if (v.Length < 1) return;
        dc.DrawLine(pen, start, end);
        var dir = v / v.Length;
        var side = new Vector(-dir.Y, dir.X);
        dc.DrawLine(pen, end, end - dir * 8 + side * 3.6);
        dc.DrawLine(pen, end, end - dir * 8 - side * 3.6);
    }

    private void Rays(DrawingContext dc, GratingSimulation data, double w, double top, double h)
    {
        var d = data.Design;
        var ink = Foreground ?? Brushes.Gray;
        double cx = w * (d.Reflective ? .78 : .29), cy = top + h * .5;
        var origin = new Point(cx, cy);
        var guide = new Pen(ink, 1, DashStyle.Dash);
        using (dc.PushOpacity(.38))
        {
            dc.DrawLine(guide, new(12, cy), new(w - 12, cy));
            dc.DrawLine(new Pen(ink, 3), new(cx, top + 9), new(cx, top + h - 9));
            for (var y = top + 11; y < top + h - 9; y += 7)
                dc.DrawLine(new Pen(ink, 1), new(cx - 5, y + 3), new(cx, y));
        }
        var alpha = d.IncidenceDeg * Math.PI / 180;
        double distance = Math.Min((cx - 21) / Math.Cos(alpha), (h / 2 - 13) / Math.Abs(Math.Sin(alpha)));
        var source = origin + new Vector(-Math.Cos(alpha), Math.Sin(alpha)) * distance;
        Arrow(dc, source, origin, new Pen(Incident, 2.4));
        Label(dc, $"α = {d.IncidenceDeg:G5}°", 18, top + 17, 0, Incident);
        Label(dc, d.Reflective ? Text("反射光栅") : Text("透射光栅"), w - 14, top + 17, 1);
        var occupied = new List<Point>();
        foreach (var r in data.Orders.OrderBy(r => r.Order == d.Order ? 0 : 1).ThenBy(r => Math.Abs(r.Order)))
        {
            if (r.Y is not double y || r.Z is not double z) continue;
            bool selected = r.Order == d.Order;
            var dir = new Vector(z, -y);
            var t = Math.Min((z < 0 ? cx - 54 : w - cx - 54) / Math.Abs(z), (h / 2 - 15) / Math.Abs(y));
            var end = origin + dir * t;
            var color = selected ? Power : Angle;
            bool dark = r.EfficiencyPercent is < 1e-12;
            using (dc.PushOpacity(dark ? .4 : selected ? 1 : Math.Clamp(12d / data.Orders.Count, .18, .85)))
                Arrow(dc, origin, end, new Pen(color, selected ? 2.8 : 1.4, dark ? DashStyle.Dash : null));
            if (occupied.Any(p => Math.Abs(p.X - end.X) < 42 && Math.Abs(p.Y - end.Y) < FontSize + 4)) continue;
            occupied.Add(end);
            Label(dc, r.Order.ToString("+0;-0;0", CultureInfo.InvariantCulture),
                end.X + (z < 0 ? -9 : 9), end.Y, z < 0 ? 1 : 0, color);
        }
        dc.DrawEllipse(ink, null, origin, 3, 3);
    }

    private void Sweep(DrawingContext dc, GratingSimulation data, double w, double h)
    {
        var d = data.Design;
        var ink = Foreground ?? Brushes.Gray;
        var size = DisplayTypography.AnalysisAxisFontSize;
        var x0 = Math.Max(65, size * 4.5);
        var width = Math.Max(1, w - x0 - Math.Max(60, size * 2.5));
        var top = Math.Max(30, size * 2);
        var height = Math.Max(1, h - 2 * top - 4);
        var angles = data.Sweep.Where(r => r.AngleDeg.HasValue).Select(r => r.AngleDeg!.Value).ToArray();
        var lo = angles.Length == 0 ? -90 : angles.Min();
        var hi = angles.Length == 0 ? 90 : angles.Max();
        var pad = Math.Max(.01, (hi - lo) * .1);
        lo -= pad; hi += pad;
        bool hasEfficiency = data.Sweep.Any(r => r.EfficiencyPercent != null);
        Label(dc, "β (°)", x0, 12, .5, Angle);
        if (hasEfficiency) Label(dc, "η (%)", x0 + width, 12, .5, Power);
        Label(dc, d.Scan == GratingScan.Wavelength ? "λ₀ (nm)" : "h (nm)", x0 + width * .5, 12, .5);
        int ticks = Math.Clamp((int)(height / (size * 1.75)), 1, 4);
        var guide = new Pen(ink, 1);
        for (int i = 0; i <= ticks; i++)
        {
            var ratio = i / (double)ticks;
            var y = top + height * (1 - ratio);
            using (dc.PushOpacity(.18)) dc.DrawLine(guide, new(x0, y), new(x0 + width, y));
            if (angles.Length > 0) Label(dc, (lo + ratio * (hi - lo)).ToString("0.###"), x0 - 7, y, 1, Angle);
            if (hasEfficiency) Label(dc, (100 * ratio).ToString("0"), x0 + width + 7, y, 0, Power);
        }
        int columns = Math.Clamp((int)(width / (size * 4.5)), 1, 4);
        for (int i = 0; i <= columns; i++)
        {
            var x = x0 + i * width / columns;
            using (dc.PushOpacity(.15)) dc.DrawLine(guide, new(x, top), new(x, top + height));
            Label(dc, (d.Start + (d.End - d.Start) * (i / (double)columns)).ToString("G5"), x, h - 15, .5);
        }
        void Curve(Func<GratingOrder, double?> fraction, IBrush color)
        {
            var pen = new Pen(color, 2);
            Point? previous = null;
            for (int i = 0; i < data.Sweep.Count; i++)
            {
                if (fraction(data.Sweep[i]) is not double value) { previous = null; continue; }
                var p = new Point(x0 + width * i / (data.Sweep.Count - 1), top + height * (1 - value));
                if (previous is Point last) dc.DrawLine(pen, last, p);
                else dc.DrawEllipse(color, null, p, 2, 2);
                previous = p;
            }
        }
        Curve(r => (r.AngleDeg - lo) / (hi - lo), Angle);
        Curve(r => r.EfficiencyPercent / 100, Power);
        if (angles.Length == 0) Label(dc, Text("倏逝（不可传播）"), w / 2, h / 2, .5);
    }
}
