using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using Cie = OpticalSystemDesign.Core.NonSequential.NonSequentialColorimetry;

namespace OpticalSystemDesign.App.Controls;

internal sealed class RaySourcePlot : Control, IDisposable
{
    private static readonly StyledProperty<IBrush?> Ink = AvaloniaProperty.Register<RaySourcePlot, IBrush?>("Ink");
    private static readonly StyledProperty<IBrush?> Paper = AvaloniaProperty.Register<RaySourcePlot, IBrush?>("Paper");
    private readonly bool _xy;
    private WriteableBitmap? _gamut;
    private NonSequentialRaySourceInfo? _source;
    static RaySourcePlot() => AffectsRender<RaySourcePlot>(Ink, Paper);

    internal RaySourcePlot(bool xy)
    {
        _xy = xy;
        DisplayTypography.TrackAnalysisAxes(this);
        Name = xy ? "ray-library-xy-plot" : "ray-library-spectrum-plot";
        ClipToBounds = true;
        this.BindThemeResource(Ink, ThemeResourceBindings.PlotText);
        this.BindThemeResource(Paper, ThemeResourceBindings.PlotBackground);
        UiLocalization.BindLanguage(this, InvalidateVisual);
    }

    internal void Display(NonSequentialRaySourceInfo? source) { _source = source; InvalidateVisual(); }
    public void Dispose() { _gamut?.Dispose(); _gamut = null; }

    public override void Render(DrawingContext dc)
    {
        var brush = GetValue(Ink) ?? Brushes.Black;
        dc.FillRectangle(GetValue(Paper) ?? Brushes.White, new Rect(Bounds.Size));
        if (Bounds.Width < 144 || Bounds.Height < 142 || _source is null) return;
        var axis = new Pen(brush, 1);
        var size = DisplayTypography.AnalysisAxisFontSize;
        void Text(string value, double x, double y, double align = .5, bool annotation = false)
        {
            var label = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                DisplayTypography.Typeface(), annotation ? DisplayTypography.BodySmall : size, brush);
            dc.DrawText(label, new Point(Math.Clamp(x - align * label.Width, 2, Math.Max(2, Bounds.Width - label.Width - 2)), y - label.Height / 2));
        }
        if (_source.Bands.Count == 0 || (_xy && _source.Chromaticity() is null))
        {
            Text(UiLocalization.Text(_source.Bands.Count == 0 ? "未提供光谱" : "无可见光响应"), Bounds.Width / 2, Bounds.Height / 2, annotation: true);
            return;
        }
        if (_xy)
        {
            var scale = Math.Min((Bounds.Width - 4 * size) / .8, (Bounds.Height - 4 * size) / .9);
            var origin = new Point((Bounds.Width - .8 * scale) / 2 + 8, (Bounds.Height + .9 * scale) / 2 - 5);
            Point Map(double x, double y) => new(origin.X + x * scale, origin.Y - y * scale);
            Point Spectral(int wave)
            {
                var (x, y, z) = Cie.Response(wave);
                return Map(x / (x + y + z), y / (x + y + z));
            }
            var locus = new StreamGeometry();
            using (var path = locus.Open())
            {
                path.BeginFigure(Spectral(360), true);
                for (int nm = 361; nm <= 830; nm++) path.LineTo(Spectral(nm));
                path.EndFigure(true);
            }
            using (dc.PushGeometryClip(locus))
                dc.DrawImage(_gamut ??= Gamut(), new Rect(Map(0, .9), Map(.8, 0)));
            using (dc.PushOpacity(.62)) dc.DrawGeometry(null, axis, locus);
            for (int i = 0; i <= 9; i++)
            {
                var v = i / 10d;
                using (dc.PushOpacity(.14))
                {
                    dc.DrawLine(axis, Map(0, v), Map(.8, v));
                    if (i <= 8) dc.DrawLine(axis, Map(v, 0), Map(v, .9));
                }
                if (i % (scale > size * 8 ? 2 : 4) == 0)
                {
                    Text(v.ToString("0.0", CultureInfo.InvariantCulture), Map(v, 0).X, origin.Y + size);
                    Text(v.ToString("0.0", CultureInfo.InvariantCulture), origin.X - 7, Map(0, v).Y, 1);
                }
            }
            dc.DrawLine(axis, origin, Map(.8, 0)); dc.DrawLine(axis, origin, Map(0, .9));
            Text("x", Map(.8, 0).X + size, origin.Y);
            Text("y", origin.X, Map(0, .9).Y - size * .8);
            if (scale > 265)
            {
                foreach (var nm in new[] { 460, 490, 510, 530, 560, 590, 620 })
                {
                    var p = Spectral(nm);
                    Text(nm.ToString(CultureInfo.InvariantCulture), p.X + (nm < 530 ? -5 : 5), p.Y - (nm < 530 ? 1 : 8), nm < 530 ? 1 : 0, annotation: true);
                }
            }
            var chroma = _source.Chromaticity()!.Value;
            var position = Map(chroma.X, chroma.Y);
            dc.DrawEllipse(null, new Pen(Brushes.White, 4), position, 6, 6);
            dc.DrawEllipse(null, new Pen(Brushes.Black, 1.8), position, 6, 6);
            dc.DrawEllipse(Brushes.Black, new Pen(Brushes.White, 1), position, 2, 2);
            return;
        }

        var bands = _source.Bands;
        var low = Math.Min(380, bands[0].Nanometers);
        var high = Math.Max(780, bands[^1].Nanometers);
        var bottom = Bounds.Height - size * 3.3;
        var height = Math.Max(1, bottom - Math.Max(34, size * 2));
        var left = size * 3.3;
        var width = Math.Max(1, Bounds.Width - left - size * 1.3);
        var maximum = bands.Max(b => b.RelativePower);
        double X(double nm) => left + (nm - low) / (high - low) * width;
        double Y(double value) => bottom - value / maximum * height;
        Text(UiLocalization.Text("相对功率 (%)"), 12, size * .7, 0);
        for (int i = 0; i <= 4; i++)
        {
            var nm = low + (high - low) * (i / 4d);
            var power = maximum * i / 4d;
            using (dc.PushOpacity(.14))
            {
                dc.DrawLine(axis, new Point(left, Y(power)), new Point(left + width, Y(power)));
                dc.DrawLine(axis, new Point(X(nm), bottom), new Point(X(nm), Y(maximum)));
            }
            if (i % (height > size * 6 ? 1 : height > size * 3 ? 2 : 4) == 0)
                Text((100 * power).ToString("G4", CultureInfo.InvariantCulture), left - 7, Y(power), 1);
            if (i % (width > size * 10 ? 1 : width > size * 5 ? 2 : 4) == 0)
                Text(nm.ToString("G5", CultureInfo.InvariantCulture), X(nm), bottom + size);
        }
        dc.DrawLine(axis, new Point(left, bottom), new Point(left, Y(maximum)));
        dc.DrawLine(axis, new Point(left, bottom), new Point(left + width, bottom));
        Text(UiLocalization.Text("波长 (nm)"), left + width / 2, Bounds.Height - size * .8);
        var stroke = Math.Clamp(width / Math.Max(1, bands.Count) * .8, 1, 4);
        foreach (var band in bands)
        {
            if (band.RelativePower <= 0) continue;
            var x = X(band.Nanometers); var y = Y(band.RelativePower);
            var color = new SolidColorBrush(SpectralColorMap.FromVisibleNanometers(band.Nanometers));
            dc.DrawLine(new Pen(color, stroke), new Point(x, bottom), new Point(x, y));
            if (bands.Count <= 16) dc.DrawEllipse(color, axis, new Point(x, y), 3.5, 3.5);
            if (bands.Count <= 4 && bands.All(b => b == band || Math.Abs(X(b.Nanometers) - x) > 42))
                Text(band.Nanometers.ToString("G5", CultureInfo.InvariantCulture), x, y - 13, annotation: true);
        }
    }

    // Chromaticity only. The preview clips to the display gamut, while the marker uses unmodified XYZ.
    private static WriteableBitmap Gamut()
    {
        const int width = 320, height = 360;
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var buffer = bitmap.Lock();
        var row = new byte[width * 4];
        for (int j = 0; j < height; j++)
        {
            for (int i = 0; i < width; i++)
            {
                double x = (i + .5) / 400, y = .9 - (j + .5) / 400, z = 1 - x - y;
                var linear = Cie.ToLinearSrgb(x, y, z);
                var rgb = Cie.ToSrgb(x, y, z, 1 / Math.Max(.001, Math.Max(linear.R, Math.Max(linear.G, linear.B))));
                row[4 * i] = (byte)Math.Round(rgb.B * 255);
                row[4 * i + 1] = (byte)Math.Round(rgb.G * 255);
                row[4 * i + 2] = (byte)Math.Round(rgb.R * 255);
                row[4 * i + 3] = 255;
            }
            Marshal.Copy(row, 0, buffer.Address + j * buffer.RowBytes, row.Length);
        }
        return bitmap;
    }
}
