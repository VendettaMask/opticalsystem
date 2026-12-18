using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using static OpticalSystemDesign.App.Laboratories.NanoInk;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

// Fixed illustration from the approved design mockup. This type has no access to the
// device, a solver or an export service. Preview values must never enter a ray trace.
internal sealed class NanoSpectrum : NanoDrawing
{
    internal sealed record Sample(int Wavelength, double Transmission, double Reflection);
    private static readonly double[] Transmission =
        [.20, .53, .72, .81, .85, .875, .892, .903, .91, .916, .92, .925, .927, .928, .93, .932, .933, .934, .935, .936, .938];
    private static readonly double[] Reflection =
        [.21, .187, .135, .092, .069, .055, .047, .042, .039, .037, .035, .034, .033, .033, .032, .032, .031, .031, .03, .03, .03];
    private int _cursor = 600;
    private bool _readout;
    internal static Sample[] Data { get; } = Enumerable.Range(450, 301).Select(Example).ToArray();
    private static Sample Example(int nm)
    {
        double t = Math.Abs(nm - 600) / 5d;
        int i = Math.Min(19, (int)t);
        double Interpolate(double[] values)
        {
            var u = Math.Min(1, t - i);
            double a = values[i], b = values[i + 1];
            double left = i == 0 ? 0 : .5 * (b - values[i - 1]);
            double right = i == 19 ? 0 : .5 * (values[i + 2] - a);
            return Math.Round(a + (b - a) * u * u * (3 - 2 * u) +
                u * (1 - u) * ((1 - u) * left - u * right), 4);
        }
        return new(nm, Interpolate(Transmission), Interpolate(Reflection));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _cursor = Math.Clamp(450 + (int)Math.Round((e.GetPosition(this).X - 57) / Math.Max(1, Bounds.Width - 82) * 300), 450, 750);
        _readout = true;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        var w = Bounds.Width; var h = Bounds.Height;
        if (w < 175 || h < 65) return;
        dc.DrawRectangle(Background, null, new Rect(Bounds.Size));
        var plot = new Rect(57, 17, w - 82, h - (h >= 142 ? 77 : 40));
        double X(int nm) => plot.X + plot.Width * (nm - 450) / 300;
        double Y(double v) => plot.Bottom - v * plot.Height;
        var grid = new Pen(ThemeBrush(ThemeResourceBindings.PlotGrid), .8);
        var blue = new Pen(Ink(DarkPlot ? "#67BFFF" : "#0751F0"), 2.4);
        var orange = new Pen(Ink(DarkPlot ? "#FFA34E" : "#F67A0F"), 2.3);
        var axis = new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis), 1.2);
        for (int nm = 450; nm <= 750; nm += w > 400 ? 50 : 100)
        {
            dc.DrawLine(grid, new(X(nm), plot.Y), new(X(nm), plot.Bottom));
            Write(dc, nm.ToString(), X(nm), plot.Bottom + 16, 13, .5);
        }
        int rows = h > 153 ? 5 : 2;
        for (int i = 0; i <= rows; i++)
        {
            double v = i / (double)rows;
            dc.DrawLine(grid, new(plot.X, Y(v)), new(plot.Right, Y(v)));
            Write(dc, v.ToString("0.0"), plot.X - 10, Y(v), 13, 1);
        }
        dc.DrawLine(axis, plot.TopLeft, plot.BottomLeft);
        dc.DrawLine(axis, plot.BottomLeft, plot.BottomRight);
        dc.DrawLine(new Pen(Foreground, 1, DashStyle.DashDot), new(X(_cursor), plot.Y), new(X(_cursor), plot.Bottom));
        foreach (var pair in new[] { (blue, true), (orange, false) })
        {
            var curve = new StreamGeometry();
            using (var path = curve.Open())
            {
                foreach (var sample in Data)
                {
                    var p = new Point(X(sample.Wavelength), Y(pair.Item2 ? sample.Transmission : sample.Reflection));
                    if (sample.Wavelength == 450) path.BeginFigure(p, false); else path.LineTo(p);
                }
                path.EndFigure(false);
            }
            dc.DrawGeometry(null, pair.Item1, curve);
        }
        if (h >= 142) Write(dc, Text("波长 (nm)"), plot.Center.X, h - 18, 14, .5);
        if (w > 420 && plot.Height > 78)
        {
            double keyWidth = CurrentLanguage == English ? 149 : 119;
            var key = new Rect(plot.Right - keyWidth - 9, plot.Y + 17, keyWidth, 52);
            dc.DrawRectangle(Background, grid, key, 3, 3);
            for (int i = 0; i < 2; i++)
            {
                double y = key.Y + 15 + 22 * i;
                dc.DrawLine(i == 0 ? blue : orange, new(key.X + 8, y), new(key.X + 33, y));
                Write(dc, Text(i == 0 ? "透射率" : "反射率"), key.X + 40, y, 13);
            }
        }
        if (_readout)
        {
            var p = Data[_cursor - 450];
            var box = new Rect(plot.X + 6, plot.Y + 12, 236, 25);
            dc.DrawRectangle(Background, grid, box);
            Write(dc, $"{_cursor} nm    T {p.Transmission:P1}    R {p.Reflection:P1}", box.X + 7, box.Center.Y);
        }
    }
}
