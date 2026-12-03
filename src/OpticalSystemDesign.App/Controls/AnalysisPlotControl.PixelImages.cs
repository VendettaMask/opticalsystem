using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Controls;

public sealed partial class AnalysisPlotControl
{
    // Complete, ordered pixel grids are images. Keep every detector sample, but
    // submit one immutable image instead of a million scene-graph rectangles.
    // Point records are immutable; verify every element's identity on reuse,
    // because an IReadOnlyList can still wrap a mutable collection.
    private readonly Dictionary<AnalysisSeriesDto, PixelImageEntry> _pixelImages = new(ReferenceEqualityComparer.Instance);
    internal int PixelImageBuildCount { get; private set; }

    private sealed record PixelImageEntry(ScientificColorMap? Map, Bitmap? Image, Rect Extent, AnalysisPointDto[] Points)
    {
        public bool Matches(IReadOnlyList<AnalysisPointDto> points)
        {
            if (Points.Length != points.Count) return false;
            for (var i = 0; i < Points.Length; i++) if (!ReferenceEquals(Points[i], points[i])) return false;
            return true;
        }
    }

    private void ClearPixelImages()
    {
        foreach (var entry in _pixelImages.Values) entry.Image?.Dispose();
        _pixelImages.Clear();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ClearPixelImages();
        base.OnDetachedFromVisualTree(e);
    }

    private bool TryDrawPixelImage(DrawingContext context, AnalysisSeriesDto series,
        Func<double, double> mapX, Func<double, double> mapY)
    {
        if (series.XQuantity != AnalysisAxisQuantity.Pixel || series.YQuantity != AnalysisAxisQuantity.Pixel
            || series.XUnit != AnalysisAxisUnit.Pixel || series.YUnit != AnalysisAxisUnit.Pixel
            || series.Points.Count > 4_194_304) return false;
        ScientificColorMap? map = series.Kind == AnalysisSeriesKind.Heatmap && !UseSeriesColorMap
            ? ScientificColorMaps.Current : null;
        if (!_pixelImages.TryGetValue(series, out var entry) || entry.Map != map || !entry.Matches(series.Points))
        {
            entry?.Image?.Dispose();
            // Bound native image retention even if a control displays many grids.
            if (!_pixelImages.ContainsKey(series) && _pixelImages.Count >= 4) ClearPixelImages();
            var image = CreatePixelImage(series, out var extent);
            _pixelImages[series] = entry = new(map, image, extent, series.Points.ToArray());
            if (image is not null) PixelImageBuildCount++;
        }
        if (entry.Image is null) return false;
        var left = mapX(entry.Extent.Left); var right = mapX(entry.Extent.Right);
        var top = mapY(entry.Extent.Bottom); var bottom = mapY(entry.Extent.Top);
        using var sampling = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None });
        using var flip = left > right ? context.PushTransform(new Matrix(-1, 0, 0, 1, left + right, 0)) : default;
        context.DrawImage(entry.Image, new Rect(Math.Min(left, right), top, Math.Abs(right - left), bottom - top));
        return true;
    }

    private Bitmap? CreatePixelImage(AnalysisSeriesDto series, out Rect extent)
    {
        extent = default;
        var points = series.Points;
        if (points.Count == 0 || points.Count > 4_194_304) return null;
        var first = points[0];
        if (!IsFinite(first)) return null;
        var width = 1;
        while (width < points.Count && points[width].Y == first.Y) width++;
        if (points.Count % width != 0) return null;
        var height = points.Count / width;
        var minimum = series.ValueMinimum ?? points.Min(p => p.Value ?? double.NaN);
        var maximum = series.ValueMaximum ?? points.Max(p => p.Value ?? double.NaN);
        var rgba = new byte[points.Count * 4];
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            var point = points[y * width + x];
            // Sparse, irregular, unordered or duplicate samples keep their
            // existing scientific-cell renderer. Do not fill missing pixels.
            if (point.X != first.X + x || point.Y != first.Y + y) return null;
            Color color;
            if (series.Kind == AnalysisSeriesKind.Heatmap)
            {
                if (point.Value is not double value || !double.IsFinite(value)) return null;
                color = ScalarColor(series, Math.Abs(maximum - minimum) <= 1e-30 ? .5 : (value - minimum) / (maximum - minimum));
            }
            else
            {
                if (point.Red is null || point.Green is null || point.Blue is null) return null;
                static byte Channel(double value) => (byte)Math.Clamp(Math.Round(Math.Clamp(value, 0, 1) * 255), 0, 255);
                color = Color.FromRgb(Channel(point.Red.Value), Channel(point.Green.Value), Channel(point.Blue.Value));
            }
            var index = ((height - 1 - y) * width + x) * 4;
            rgba[index] = color.B; rgba[index + 1] = color.G; rgba[index + 2] = color.R; rgba[index + 3] = color.A;
        }
        var pin = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            extent = new Rect(first.X - .5, first.Y - .5, width, height);
            return new Bitmap(Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Unpremul,
                pin.AddrOfPinnedObject(), new PixelSize(width, height), new Vector(96, 96), width * 4);
        }
        finally { pin.Free(); }
    }
}
