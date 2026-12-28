using Avalonia;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Laboratories.NanoInk;

namespace OpticalSystemDesign.App.Laboratories;

// Polar angle is radial, not the direction cosine. Both hemispheres share
// the same XY axes. Split disks show acceptance, not a power density.
internal sealed class NanoAnglePlot : NanoDrawing
{
    internal NanoAnglePlot() => DisplayTypography.TrackAnalysisAxes(this);

    private IReadOnlyList<NanoDiffractionOrder> _orders = [];
    private int _selected = -1;
    private NanoScene _scene = NanoScene.Example;

    internal void Show(IReadOnlyList<NanoDiffractionOrder> orders, NanoScene scene)
    {
        _orders = orders;
        _scene = scene;
        SelectOrder(-1);
    }

    internal void SelectOrder(int index)
    {
        _selected = index;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        dc.DrawRectangle(Background, null, new Rect(Bounds.Size));
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var size = DisplayTypography.AnalysisAxisFontSize;
        double radius = Math.Min(center.X - 2 * size, center.Y - size * 1.5);
        if (radius < 28 || _orders.Count == 0) return;
        var grid = new Pen(ThemeBrush(ThemeResourceBindings.PlotGrid), 1);
        var axis = new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis), 1);
        var blue = Ink(DarkPlot ? "#67BFFF" : "#0751F0");
        var orange = Ink(DarkPlot ? "#FFA34E" : "#F67A0F");
        Point Project(NanoDirection d)
        {
            double az = (d.AzimuthDegrees ?? 0) * Math.PI / 180;
            return center + new Point(Math.Cos(az), -Math.Sin(az)) * (radius * d.PolarDegrees / 90);
        }
        for (int j = 1; j <= 3; j++)
            dc.DrawEllipse(null, j == 3 ? axis : grid, center, j * radius / 3, j * radius / 3);
        dc.DrawLine(grid, center - new Point(radius, 0), center + new Point(radius, 0));
        dc.DrawLine(grid, center - new Point(0, radius), center + new Point(0, radius));
        WriteAxis(dc, "+X", center.X + radius + 3, center.Y);
        WriteAxis(dc, "+Y", center.X, center.Y - radius - size * .75, .5);
        WriteAxis(dc, "90°", center.X + .75 * radius, center.Y + .85 * radius);
        Write(dc, "T", 6, 10, 12, brush: blue, bold: true);
        Write(dc, "R", 22, 10, 12, brush: orange, bold: true);
        void Cone(NanoDetector detector, IBrush ink)
        {
            if (detector is { TiltDegrees: 0, HalfAngleDegrees: 90 }) return;
            var d = detector.Axis;
            var (sin, cos) = Math.SinCos(detector.HalfAngleDegrees * Math.PI / 180);
            var (sy, sx) = Math.SinCos(detector.AzimuthDegrees * Math.PI / 180);
            var line = new Pen(ink, 1.2, DashStyle.Dash);
            Point? previous = null;
            for (int i = 0; i <= 144; i++)
            {
                var (a, b) = Math.SinCos(2 * Math.PI * i / 144);
                double z = d.Normal * cos - Math.Sin(detector.TiltDegrees * Math.PI / 180) * b * sin;
                if (z < -1e-12) { previous = null; continue; }
                var p = Project(new(d.X * cos + (b * d.Normal * sx - a * sy) * sin,
                    d.Y * cos + (b * d.Normal * sy + a * sx) * sin, z));
                if (previous is { } prev) dc.DrawLine(line, prev, p);
                previous = p;
            }
            if (detector.HalfAngleDegrees == 0) dc.DrawEllipse(null, new Pen(ink, 1.2), Project(d), 6, 6);
        }
        Cone(_scene.TransmittedDetector, blue);
        Cone(_scene.ReflectedDetector, orange);
        for (int i = 0; i < _orders.Count; i++)
        {
            var o = _orders[i];
            var p = Project(o.Direction);
            dc.DrawEllipse(Background, axis, p, 4, 4);
            if (o.InTransmissionCone)
                using (dc.PushClip(new Rect(p.X - 4, p.Y - 4, 4, 8))) dc.DrawEllipse(blue, null, p, 4, 4);
            if (o.InReflectionCone)
                using (dc.PushClip(new Rect(p.X, p.Y - 4, 4, 8))) dc.DrawEllipse(orange, null, p, 4, 4);
            if (i == _selected) dc.DrawEllipse(null, new Pen(Foreground, 1.5), p, 7, 7);
        }
    }
}
