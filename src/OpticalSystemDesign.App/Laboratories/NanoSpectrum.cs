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
    internal NanoSpectrum() => DisplayTypography.TrackAnalysisAxes(this);

    private double LeftMargin => Math.Max(57, DisplayTypography.AnalysisAxisFontSize * 2.5);
    private double PlotWidth => Math.Max(1, Bounds.Width - LeftMargin - Math.Max(25, DisplayTypography.AnalysisAxisFontSize * 1.5));
    private double? _cursor;
    internal Action<double>? SelectedWavelength;
    internal void SetCursor(double? wavelength)
    {
        _cursor = wavelength;
        InvalidateVisual();
    }
    private bool _readout;
    private string _placeholder = "";
    internal IReadOnlyList<NanoSpectrumSample> Data { get; private set; } = [];

    internal static string UnresolvedLabel(NanoSpectrumSample sample) => sample.OrderReview is { } review
        ? Text(!review.PowerValid ? "功率校验未通过" : review.OrdersStable ? "分解方法差异超限" : "阶数差异超限") :
        sample.RcwaPowerInvalid ? Text("功率校验未通过") :
        sample.Cutoff != null || sample.RcwaCutoffUnresolved ? Text("截止未核验") :
        sample.MeshReview is { TimeStable: true, Consistent: false } ? Text("网格差异超限") : Text("未收敛");

    internal void ShowSpectrum(IReadOnlyList<NanoSpectrumSample> samples, double wavelength, string placeholder)
    {
        Data = samples;
        _placeholder = placeholder;
        _cursor = samples.Count > 0 && wavelength >= samples[0].Wavelength && wavelength <= samples[^1].Wavelength
            ? samples.MinBy(s => Math.Abs(s.Wavelength - wavelength))!.Wavelength : null;
        _readout = false;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Data.Count == 0) return;
        var fraction = Math.Clamp((e.GetPosition(this).X - LeftMargin) / PlotWidth, 0, 1);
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
        var size = DisplayTypography.AnalysisAxisFontSize;
        double top = (legend ? 22 : 5) + size * .75;
        var showTitle = h >= Math.Max(142, size * 5 + top);
        var plot = new Rect(LeftMargin, top, PlotWidth, Math.Max(1, h - top - size * (showTitle ? 3.5 : 1.7)));
        double start = Data[0].Wavelength, span = Data[^1].Wavelength - start;
        double X(double nm) => span == 0 ? plot.Center.X : plot.X + plot.Width * (nm - start) / span;
        double Y(double v) => plot.Bottom - v * plot.Height;
        var grid = new Pen(ThemeBrush(ThemeResourceBindings.PlotGrid), .8);
        var blue = new Pen(Ink(DarkPlot ? "#67BFFF" : "#0751F0"), 2.4);
        var orange = new Pen(Ink(DarkPlot ? "#FFA34E" : "#F67A0F"), 2.3);
        var axis = new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis), 1.2);
        int ticks = Math.Min(Math.Clamp((int)(plot.Width / (size * (span < Data.Count - 1 ? 5 : 3.5))), 1, 6), Data.Count - 1);
        for (int i = 0; i <= ticks; i++)
        {
            double nm = Data[(int)Math.Round((double)i * (Data.Count - 1) / Math.Max(1, ticks))].Wavelength;
            dc.DrawLine(grid, new(X(nm), plot.Y), new(X(nm), plot.Bottom));
            WriteAxis(dc, nm.ToString(), X(nm), plot.Bottom + size, .5);
        }
        int rows = Math.Clamp((int)(plot.Height / (1.5 * size)), 1, h > 153 ? 5 : 2);
        for (int i = 0; i <= rows; i++)
        {
            double v = i / (double)rows;
            dc.DrawLine(grid, new(plot.X, Y(v)), new(plot.Right, Y(v)));
            WriteAxis(dc, v.ToString("0.0"), plot.X - 10, Y(v), 1);
        }
        dc.DrawLine(axis, plot.TopLeft, plot.BottomLeft);
        dc.DrawLine(axis, plot.BottomLeft, plot.BottomRight);
        if (_cursor is double selected)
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
        if (showTitle) WriteAxis(dc, Text("波长 (nm)"), plot.Center.X, h - size * .8, .5);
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
        if (_readout && _cursor is double nmReadout)
        {
            var p = Data.First(s => s.Wavelength == nmReadout);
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
