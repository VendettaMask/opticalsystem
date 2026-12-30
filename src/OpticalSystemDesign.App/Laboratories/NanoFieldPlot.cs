using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed class NanoFieldPlot : NanoDrawing, IDisposable
{
    private WriteableBitmap? _image;
    private Rect _area;
    private Point? _pointer;
    private int _mode;
    private bool _equalScale;
    private string _status = "";
    private double _low, _high, _peak;
    internal NanoFieldSlice? Frame { get; private set; }

    internal NanoFieldPlot()
    {
        AutomationProperties.SetName(this, Text("场分布"));
        DisplayTypography.TrackAnalysisAxes(this);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    internal void Show(NanoFieldSlice? frame, string status)
    {
        bool sameMaterial = _mode == 4 && frame?.Dielectric != null && ReferenceEquals(Frame?.Dielectric, frame.Dielectric);
        Frame = frame;
        _status = status;
        if (!sameMaterial) Rebuild();
    }

    internal void SetMode(int index)
    {
        if (index is < 0 or > 4) return;
        _mode = index;
        Rebuild();
    }

    internal void SetAspect(bool equal)
    {
        _equalScale = equal;
        InvalidateVisual();
    }

    public void Dispose()
    {
        _image?.Dispose();
        _image = null;
    }

    private double ScalarAt(NanoFieldSlice frame, int i) => _mode == 4
        ? frame.Dielectric!.IndexAt(i).Real : Scalar(frame.Values[i]);

    private double Scalar(Complex z) => _mode switch
    {
        0 => z.Magnitude,
        1 => DisplayPhase(z, _peak),
        2 => z.Real,
        _ => z.Imaginary
    };

    // This mask only affects phase labels and colours. The recorded
    // complex field, time-window checks and power are preserved.
    internal static double DisplayPhase(Complex value, double peak) =>
        value.Magnitude <= 1e-6 * peak ? double.NaN : value.Phase * (180 / Math.PI);

    private static readonly Color[] Amplitude =
        [Color.Parse("#190D49"), Color.Parse("#3050A5"), Color.Parse("#108792"), Color.Parse("#59C868"), Color.Parse("#FFE34D")];
    private static readonly Color[] Phase =
        [Color.Parse("#425AC1"), Color.Parse("#00ABA8"), Color.Parse("#FFE873"), Color.Parse("#E74C68"), Color.Parse("#425AC1")];
    private static readonly Color[] Signed =
        [Color.Parse("#1353B5"), Color.Parse("#F9FBFF"), Color.Parse("#C7324D")];

    private Color At(double t)
    {
        var scale = _mode switch { 0 or 4 => Amplitude, 1 => Phase, _ => Signed };
        double x = Math.Clamp(t, 0, 1) * (scale.Length - 1);
        int k = Math.Min((int)x, scale.Length - 2);
        var p = scale[k];
        var q = scale[k + 1];
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (x - k) * (b - a));
        return Color.FromRgb(Mix(p.R, q.R), Mix(p.G, q.G), Mix(p.B, q.B));
    }

    private void Rebuild()
    {
        Dispose();
        InvalidateVisual();
        if (Frame is not { } frame) return;
        if (_mode == 4)
        {
            if (frame.Dielectric == null) return;
            _low = double.PositiveInfinity;
            _high = double.NegativeInfinity;
            for (int i = 0; i < frame.Values.Count; ++i)
            {
                double n = ScalarAt(frame, i);
                _low = Math.Min(_low, n);
                _high = Math.Max(_high, n);
            }
            if (_high - _low < 1e-12 * _high) _low = 0;
        }
        else
        {
            _peak = frame.Values.Max(z => z.Magnitude);
            _high = _mode switch { 0 => _peak, 1 => 180, _ => frame.Values.Max(z => Math.Abs(Scalar(z))) };
            _low = _mode == 0 ? 0 : -_high;
        }
        _image = new WriteableBitmap(new PixelSize(frame.Width, frame.Height),
            new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var dst = _image.Lock();
        var row = new byte[frame.Width * 4];
        for (int y = 0; y < frame.Height; ++y)
        {
            for (int x = 0; x < frame.Width; ++x)
            {
                double v = ScalarAt(frame, (frame.Height - 1 - y) * frame.Width + x);
                var color = double.IsNaN(v) ? Colors.Gray :
                    At(_high > _low ? (v - _low) / (_high - _low) : _mode == 0 ? 0 : .5);
                row[4 * x] = color.B;
                row[4 * x + 1] = color.G;
                row[4 * x + 2] = color.R;
                row[4 * x + 3] = 255;
            }
            Marshal.Copy(row, 0, dst.Address + y * dst.RowBytes, row.Length);
        }
    }

    internal static Point? ProbePosition(NanoFieldSlice f)
    {
        var m = f.Monitor;
        if (m.Probe is not { } p) return null;
        var (u, v, normal) = m.Plane switch
        {
            NanoFieldPlane.XY => (p.XNm, p.YNm, p.ZNm),
            NanoFieldPlane.XZ => (p.XNm, p.ZNm, p.YNm),
            _ => (p.YNm, p.ZNm, p.XNm)
        };
        if (m.Section is { } cut)
        {
            var (st, ct) = Math.SinCos(cut.TiltDegrees * Math.PI / 180);
            var (sa, ca) = Math.SinCos(cut.AzimuthDegrees * Math.PI / 180);
            double dx = p.XNm - cut.XNm, dy = p.YNm - cut.YNm, dz = p.ZNm - m.OffsetNm;
            double radial = dx * ca + dy * sa;
            if (Math.Abs(radial * st + dz * ct) > 1e-9) return null;
            u = radial * ct - dz * st;
            v = dy * ca - dx * sa;
        }
        else if (normal != m.OffsetNm) return null;
        double x = ((u - f.LeftNm) / f.DuNm + .5) / f.Width;
        double y = 1 - ((v - f.BottomNm) / f.DvNm + .5) / f.Height;
        return x is >= 0 and <= 1 && y is >= 0 and <= 1 ? new Point(x, y) : null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        double w = Bounds.Width, h = Bounds.Height;
        dc.DrawRectangle(Background, null, new Rect(Bounds.Size));
        if (Frame is not { } f || _image == null)
        {
            Write(dc, _status, w / 2, h / 2, 14, .5);
            return;
        }
        var m = f.Monitor;
        string plane = m.Section == null ? m.Plane.ToString() : "UV";
        string pol = f.DipoleAxis is { } source
            ? $"{Text(source >= NanoFieldComponent.Hx ? "磁偶极子" : "电偶极子")} {source}" : m.IsS ? "s" : "p";
        string axis = m.Plane switch { NanoFieldPlane.XZ => "Y", NanoFieldPlane.YZ => "X", _ => "Z" };
        if (f.Source is { Dimensions: > 0 } profile)
            pol = $"{Text(profile.Dimensions == 1 ? "线源" : profile.Dimensions == 2 ? "面源" : "体源")} {f.DipoleAxis}";
        if (f.Source?.VacuumMode == true) pol = $"{Text("真空零级模式源 (+Z)")} {f.DipoleAxis}";
        if (f.Excitations is { } sources) pol = $"{Text("光源")} × {sources.Count}";
        string subject = _mode == 4 ? "n" : $"{m.Component} ({pol})";
        string legend = $"{plane}  ·  {axis} = {m.OffsetNm:G5} nm  ·  {subject}  ·  {m.WavelengthNm:G7} nm";
        string title = _mode != 4 ? f.ContinuousWave is { } cw ? $"CW  ·  BiCGSTAB(L) × {cw.Iterations}" :
            $"{_status}  ·  {f.TimeFs:G5} fs" :
            Text("网格折射率") + (f.Dielectric!.UsesLorentzPoles ? "" : "  ·  " + Text("未计入电导损耗"));
        bool wide = w >= 640;
        Write(dc, title, 10, 14, 13, bold: true);
        if (wide) Write(dc, legend, w - 12, 14, 13, 1);
        else Write(dc, legend, 10, 36, 13);
        double size = DisplayTypography.AnalysisAxisFontSize;
        double left = Math.Min(w * .25, size * 4.3), right = Math.Min(w * .32, size * 5.8);
        bool compact = h < 230;
        double top = (wide ? 32 : 54) + (compact ? .5 : 1.6) * size;
        double width = w - left - right, height = h - top - (compact ? 1.8 : 2.8) * size;
        if (height < 16 || width < 16) return;
        _area = new Rect(left, top, width, height);
        if (_equalScale)
        {
            double scale = Math.Min(width / (f.Width * f.DuNm), height / (f.Height * f.DvNm));
            double dx = scale * f.Width * f.DuNm, dy = scale * f.Height * f.DvNm;
            _area = new Rect(left + .5 * (width - dx), top + .5 * (height - dy), dx, dy);
        }
        dc.DrawImage(_image, _area);
        var edge = new Pen(ThemeBrush(ThemeResourceBindings.PlotAxis), 1);
        dc.DrawRectangle(null, edge, _area);
        double X(int i) => _area.X + (i + .5) * _area.Width / f.Width;
        double Y(int j) => _area.Bottom - (j + .5) * _area.Height / f.Height;
        double U(int i) => f.LeftNm + i * f.DuNm;
        double V(int j) => f.BottomNm + j * f.DvNm;
        static IEnumerable<int> Ticks(int count, double span, double spacing)
        {
            int n = Math.Min(count - 1, Math.Min(5, (int)(span / spacing)));
            if (n == 0) yield return count / 2;
            else for (int i = 0; i <= n; i++) yield return (int)Math.Round(i * (count - 1d) / n);
        }
        foreach (int i in Ticks(f.Width, _area.Width, size * 4.4))
        {
            dc.DrawLine(edge, new(X(i), _area.Bottom), new(X(i), _area.Bottom + 4));
            WriteAxis(dc, U(i).ToString("G4"), X(i), _area.Bottom + size, .5);
        }
        foreach (int j in Ticks(f.Height, _area.Height, size * 1.8))
        {
            dc.DrawLine(edge, new(_area.X - 4, Y(j)), new(_area.X, Y(j)));
            WriteAxis(dc, V(j).ToString("G4"), _area.X - 8, Y(j), 1);
        }
        if (!compact)
        {
            WriteAxis(dc, $"{plane[0]} (nm)", _area.Center.X, _area.Bottom + 2.15 * size, .5);
            WriteAxis(dc, $"{plane[1]} (nm)", _area.X - 8, _area.Y - size, 1);
        }
        else WriteAxis(dc, $"{plane} (nm)", _area.X - 5, _area.Bottom + size, 1);
        double bx = _area.Right + 16;
        for (int k = 0; k < 96; k++)
        {
            double t = k / 95d;
            dc.FillRectangle(new SolidColorBrush(At(t)), new Rect(bx, _area.Y + (95 - k) * _area.Height / 96, 14, _area.Height / 96 + .5));
        }
        string Tick(double n) => _mode == 1 ? $"{n:G3}°" : n.ToString("G3");
        WriteAxis(dc, Tick(_high), bx + 20, _area.Y);
        if (_area.Height > 4 * size) WriteAxis(dc, Tick((_high + _low) / 2), bx + 20, _area.Center.Y);
        if (_area.Height > 2 * size) WriteAxis(dc, Tick(_low), bx + 20, _area.Bottom);
        if (ProbePosition(f) is { } position)
        {
            var center = new Point(_area.Left + position.X * _area.Width, _area.Top + position.Y * _area.Height);
            using var clip = dc.PushClip(_area);
            dc.DrawEllipse(null, new Pen(Brushes.Black, 3.5), center, 6, 6);
            dc.DrawEllipse(null, new Pen(Brushes.White, 1.8), center, 6, 6);
            dc.DrawEllipse(Brushes.Black, null, center, 1.5, 1.5);
        }
        if (_pointer is not { } pt || !_area.Contains(pt)) return;
        int col = Math.Clamp((int)((pt.X - _area.X) * f.Width / _area.Width), 0, f.Width - 1);
        int row = Math.Clamp((int)((_area.Bottom - pt.Y) * f.Height / _area.Height), 0, f.Height - 1);
        int pixel = row * f.Width + col;
        var value = ScalarAt(f, pixel);
        var reading = double.IsNaN(value) ? "—" : value.ToString("G6") + (_mode == 1 ? "°" : "");
        dc.DrawEllipse(null, new Pen(Brushes.White, 1.5), new Point(X(col), Y(row)), 4, 4);
        if (_mode == 4)
            reading = "n " + reading + (f.Dielectric!.UsesLorentzPoles ? $"   k {f.Dielectric.IndexAt(pixel).Imaginary:G5}" : "");
        var text = $"({U(col):G5}, {V(row):G5}) nm   {reading}";
        double box = Math.Min(w - 2, _mode == 4 ? 324 : 264);
        double x0 = Math.Clamp(pt.X + 14, 0, Math.Max(0, w - box - 1)), y0 = Math.Max(0, pt.Y - 35);
        dc.DrawRectangle(Background, edge, new Rect(x0, y0, box, 27));
        Write(dc, text, x0 + 7, y0 + 13, 13);
    }
}
