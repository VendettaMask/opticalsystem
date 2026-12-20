using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Laboratories.NanoInk;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed class NanoSpectrum : NanoDrawing
{
    private int? _cursor;
    internal Action<int>? SelectedWavelength;
    internal void SetCursor(int? wavelength)
    {
        _cursor = wavelength;
        InvalidateVisual();
    }
    private bool _readout;
    private string _placeholder = "";
    internal IReadOnlyList<NanoSpectrumSample> Data { get; private set; } = [];

    internal static string UnresolvedLabel(NanoSpectrumSample sample) => sample.Cutoff != null ? Text("截止未核验") :
        sample.MeshReview is { TimeStable: true, Consistent: false } ? Text("网格差异超限") : Text("未收敛");

    internal void ShowSpectrum(IReadOnlyList<NanoSpectrumSample> samples, double wavelength, string placeholder)
    {
        Data = samples;
        _placeholder = placeholder;
        _cursor = samples.Count > 0 && wavelength >= samples[0].Wavelength && wavelength <= samples[^1].Wavelength
            ? (int)Math.Round(wavelength) : null;
        _readout = false;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Data.Count == 0) return;
        var fraction = Math.Clamp((e.GetPosition(this).X - 57) / Math.Max(1, Bounds.Width - 82), 0, 1);
        _cursor = Data[(int)Math.Round(fraction * (Data.Count - 1))].Wavelength;
        _readout = true;
        SelectedWavelength?.Invoke(_cursor.Value);
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        var w = Bounds.Width; var h = Bounds.Height;
        if (w < 175 || h < 65) return;
        dc.DrawRectangle(Background, null, new Rect(Bounds.Size));
        if (Data.Count == 0)
        {
            Write(dc, Text(_placeholder), w / 2, h / 2, 13, .5);
            return;
        }
        bool legend = w > 325 && h >= 115;
        double top = legend ? 32 : 17;
        var plot = new Rect(57, top, w - 82, h - top - (h >= 142 ? 60 : 23));
        int start = Data[0].Wavelength, span = Data[^1].Wavelength - start;
        double X(int nm) => span == 0 ? plot.Center.X : plot.X + plot.Width * (nm - start) / span;
        double Y(double v) => plot.Bottom - v * plot.Height;
        var grid = new Pen(ThemeBrush(ThemeResourceBindings.PlotGrid), .8);
        var blue = new Pen(Ink(DarkPlot ? "#67BFFF" : "#0751F0"), 2.4);
        var orange = new Pen(Ink(DarkPlot ? "#FFA34E" : "#F67A0F"), 2.3);
        var axis = new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis), 1.2);
        int ticks = Math.Min(w > 400 ? 6 : 3, span);
        for (int i = 0; i <= ticks; i++)
        {
            int nm = start + (int)Math.Round((double)i * span / Math.Max(1, ticks));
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
        if (_cursor is int selected)
            dc.DrawLine(new Pen(Foreground, 1, DashStyle.DashDot), new(X(selected), plot.Y), new(X(selected), plot.Bottom));
        foreach (var pair in new[] { (blue, true), (orange, false) })
        {
            var curve = new StreamGeometry();
            using (var path = curve.Open())
            {
                bool drawing = false;
                foreach (var sample in Data)
                {
                    if (!sample.Resolved)
                    {
                        if (drawing) path.EndFigure(false);
                        drawing = false;
                        continue;
                    }
                    var p = new Point(X(sample.Wavelength), Y(pair.Item2 ? sample.Transmission : sample.Reflection));
                    if (drawing) path.LineTo(p); else path.BeginFigure(p, false);
                    drawing = true;
                }
                if (drawing) path.EndFigure(false);
            }
            dc.DrawGeometry(null, pair.Item1, curve);
            var marker = new Pen(pair.Item1.Brush, 1.2);
            for (int i = 0; i < Data.Count; i++)
            {
                var sample = Data[i];
                bool isolated = (i == 0 || !Data[i - 1].Resolved) && (i + 1 == Data.Count || !Data[i + 1].Resolved);
                if (sample.Resolved && (isolated || sample.Cutoff?.Verified == true))
                {
                    double y = Y(pair.Item2 ? sample.Transmission : sample.Reflection);
                    dc.DrawEllipse(Background, marker, new Point(X(sample.Wavelength), y), 2.2, 2.2);
                }
            }
        }
        if (h >= 142) Write(dc, Text("波长 (nm)"), plot.Center.X, h - 18, 14, .5);
        if (legend)
        {
            double keyWidth = CurrentLanguage == English ? 135 : 92;
            for (int i = 0; i < 2; i++)
            {
                double x = plot.Right - (2 - i) * keyWidth;
                dc.DrawLine(i == 0 ? blue : orange, new(x, 13), new(x + 23, 13));
                Write(dc, Text(i == 0 ? "透射率" : "反射率"), x + 29, 13, 13);
            }
        }
        if (_readout && _cursor is int nmReadout)
        {
            var p = Data[nmReadout - start];
            bool checkedPoint = p.Cutoff?.Verified == true;
            var box = new Rect(plot.X + 6, plot.Y + 4, checkedPoint ? 292 : 234, 23);
            dc.DrawRectangle(Background, grid, box);
            var label = p.Resolved ? $"T {p.Transmission:P1}    R {p.Reflection:P1}" :
                UnresolvedLabel(p);
            if (checkedPoint) label = (p.Cutoff!.VerifiedFourierOrder != null ? "RCWA   " : "FDFD   ") + label;
            Write(dc, $"{_cursor} nm    {label}", box.X + 7, box.Center.Y);
        }
    }
}
