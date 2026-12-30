using System.Numerics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed class NanoTimePlot : NanoDrawing
{
    private int _mode;
    private int? _cursor;
    private Rect _area;
    private StreamGeometry? _line;
    private double _high, _low;
    internal NanoTimeTrace? Trace { get; private set; }

    internal NanoTimePlot()
    {
        Focusable = true;
        AutomationProperties.SetName(this, Text("时域探针"));
        DisplayTypography.TrackAnalysisAxes(this);
    }

    internal void ShowTrace(NanoTimeTrace? trace)
    {
        Trace = trace;
        SetCursor(null);
        _line = null;
        InvalidateVisual();
    }

    internal void SetMode(int mode)
    {
        if (mode is < 0 or > 2) return;
        _mode = mode;
        _line = null;
        InvalidateVisual();
    }

    private double Value(Complex z) => _mode switch { 1 => z.Real, 2 => z.Imaginary, _ => z.Magnitude };

    private void SetCursor(int? step)
    {
        if (_cursor == step) return;
        _cursor = step;
        AutomationProperties.SetHelpText(this, step == null ? "" : Readout(step.Value));
        InvalidateVisual();
    }

    private string Readout(int step)
    {
        var trace = Trace!;
        var z = trace.Samples[step];
        return $"{trace.SampleTimeFs(step):G7} fs   |F| {z.Magnitude:G6}   Re {z.Real:G6}   Im {z.Imaginary:G6}";
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Trace == null || e.Key is not (Key.Home or Key.End or Key.Left or Key.Right or Key.Escape)) return;
        int last = Trace.Samples.Count - 1;
        SetCursor(e.Key switch
        {
            Key.Escape => null, Key.Home => 0, Key.End => last,
            Key.Left => Math.Max(0, (_cursor ?? last) - 1),
            _ => Math.Min(last, (_cursor ?? 0) + 1)
        });
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        SetCursor(Trace == null || _area.Width <= 0 || !_area.Contains(p) ? null :
            (int)Math.Round((p.X - _area.X) / _area.Width * (Trace.Samples.Count - 1)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetCursor(null);
    }

    private double X(int i) => _area.Left + _area.Width * i / (Trace!.Samples.Count - 1);
    private double Y(double v) => _high > _low
        ? _area.Bottom - _area.Height * (v - _low) / (_high - _low) : _area.Center.Y;

    // Display only. Preserve both extrema of every screen column, in time
    // order, while the cursor always reads a single original Yee step.
    private StreamGeometry BuildLine(IReadOnlyList<Complex> samples)
    {
        _high = 0;
        for (int i = 0; i < samples.Count; i++) _high = Math.Max(_high, Math.Abs(Value(samples[i])));
        _low = _mode == 0 ? 0 : -_high;
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        Point At(int i) => new(X(i), Y(Value(samples[i])));
        path.BeginFigure(At(0), false);
        int columns = Math.Min(samples.Count, (int)Math.Ceiling(_area.Width));
        for (int k = 0; k < columns; k++)
        {
            int a = (int)((long)k * samples.Count / columns), b = (int)((long)(k + 1) * samples.Count / columns);
            int min = a, max = a;
            for (int i = a + 1; i < b; i++)
            {
                double v = Value(samples[i]);
                if (v < Value(samples[min])) min = i;
                if (v > Value(samples[max])) max = i;
            }
            path.LineTo(At(Math.Min(min, max)));
            if (min != max) path.LineTo(At(Math.Max(min, max)));
        }
        path.LineTo(At(samples.Count - 1));
        path.EndFigure(false);
        return geometry;
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        dc.DrawRectangle(Background, null, new Rect(Bounds.Size));
        if (Trace is not { Samples.Count: > 1 } trace) return;
        double size = DisplayTypography.AnalysisAxisFontSize;
        double left = Math.Min(size * 5.4, Bounds.Width * .31);
        double width = Bounds.Width - left - size * 3.8, height = Bounds.Height - size * 2.5;
        if (width < 30 || height < 15) return;
        var area = new Rect(left, .85 * size, width, height);
        if (_area != area) { _area = area; _line = null; }
        _line ??= BuildLine(trace.Samples);
        var edge = new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis), 1);
        dc.DrawLine(edge, _area.TopLeft, _area.BottomLeft);
        dc.DrawLine(edge, new(left, Y(0)), new(_area.Right, Y(0)));
        int last = trace.Samples.Count - 1;
        int ticks = Math.Clamp((int)(width / (size * 5)), 1, 6);
        for (int k = 0; k <= ticks; k++)
        {
            int step = (int)Math.Round(last * (double)k / ticks);
            double x = X(step);
            dc.DrawLine(edge, new(x, _area.Bottom), new(x, _area.Bottom + 4));
            WriteAxis(dc, trace.SampleTimeFs(step).ToString("G4"), x, _area.Bottom + size, .5);
        }
        WriteAxis(dc, "fs", Bounds.Width - 6, _area.Bottom + size, 1);
        WriteAxis(dc, _high.ToString("G4"), left - 8, Y(_high), 1);
        if (_high > 0 && height > size * 1.5)
            WriteAxis(dc, _low.ToString("G4"), left - 8, Y(_low), 1);
        if (_high > 0 && height > size * 3.2)
            WriteAxis(dc, ((_high + _low) / 2).ToString("G4"), left - 8, _area.Center.Y, 1);
        dc.DrawGeometry(null, new Pen(ThemeBrush(ThemeResourceBindings.TextAccent), 1.5), _line);
        if (_cursor is not { } index) return;
        dc.DrawLine(edge, new(X(index), _area.Y), new(X(index), _area.Bottom));
        var reading = Readout(index);
        dc.DrawRectangle(Background, edge, new Rect(4, 2, Math.Min(Bounds.Width - 8, 432), 26));
        Write(dc, reading, 10, 15);
    }
}
