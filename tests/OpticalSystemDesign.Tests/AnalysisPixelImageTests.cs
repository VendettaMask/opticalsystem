using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class AnalysisPixelImageTests
{
    [Fact]
    public async Task PixelImagesKeepOrientationColorsAndRepaintWithoutRecomputingOrRebuildingOnResize()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(GeometricImageWindowTests));
        await session.Dispatch(() =>
        {
            ScientificColorMaps.Configure(new());
            var source = Pixels();
            var plot = new AnalysisPlotControl
            {
                Series = [source],
                PlotOptions = new(HideAxes: true,
                XMinimum: -.5, XMaximum: 1.5, YMinimum: -.5, YMaximum: 1.5)
            };
            var window = new Window { Content = plot, Width = 400, Height = 400 };
            try
            {
                window.Show(); Tick(window);
                using (var bitmap = Draw(window))
                {
                    AssertColor(bitmap, 100, 300, ScientificColorMaps.ColorFor(ScientificColorMap.Viridis, 0));
                    AssertColor(bitmap, 300, 100, ScientificColorMaps.ColorFor(ScientificColorMap.Viridis, 1));
                }
                var builds = plot.PixelImageBuildCount;
                Assert.Equal(1, builds);
                window.Width = 500; Tick(window);
                using (var bitmap = Draw(window)) AssertColor(bitmap, 125, 300, ScientificColorMaps.ColorFor(ScientificColorMap.Viridis, 0));
                Assert.Equal(builds, plot.PixelImageBuildCount);
                ScientificColorMaps.Configure(new() { AnalysisColorMap = "RedBlue" }); Tick(window);
                using (var bitmap = Draw(window)) AssertColor(bitmap, 125, 300, ScientificColorMaps.ColorFor(ScientificColorMap.RedBlue, 0));
                Assert.Equal(builds + 1, plot.PixelImageBuildCount);
                Assert.Same(source.Points, plot.Series[0].Points);
                Assert.Same(source, AnalysisPlotControl.NormalizeSeriesUnits([source])[0]);
                plot.PlotOptions = plot.PlotOptions with { ReverseX = true }; Tick(window);
                using (var bitmap = Draw(window)) AssertColor(bitmap, 375, 300, ScientificColorMaps.ColorFor(ScientificColorMap.RedBlue, 0));
                Assert.Equal(builds + 1, plot.PixelImageBuildCount);
                plot.Series = [source with { Points = source.Points.Select(p => p with { Value = 1 - p.Value }).ToArray() }]; Tick(window);
                using (var bitmap = Draw(window)) AssertColor(bitmap, 375, 300, ScientificColorMaps.ColorFor(ScientificColorMap.RedBlue, 1));
                Assert.Equal(builds + 2, plot.PixelImageBuildCount);
                var mutable = (AnalysisPointDto[])plot.Series[0].Points;
                mutable[0] = mutable[0] with { Value = 0 }; Tick(window);
                using (var bitmap = Draw(window)) AssertColor(bitmap, 375, 300, ScientificColorMaps.ColorFor(ScientificColorMap.RedBlue, 0));
                Assert.Equal(builds + 3, plot.PixelImageBuildCount); // Same list/series, changed immutable element.
                mutable[0] = mutable[0] with { X = 10 }; Tick(window);
                using (var changedCoordinates = Draw(window)) { }
                Assert.Equal(builds + 3, plot.PixelImageBuildCount); // Irregular coordinates must invalidate the old image.
                plot.Series = [source with { Points = [source.Points[0], source.Points[3]] }]; Tick(window);
                using var sparse = Draw(window);
                Assert.Equal(builds + 3, plot.PixelImageBuildCount); // Missing pixels retain the cell renderer.
            }
            finally { window.Close(); ScientificColorMaps.Configure(new()); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ExplicitRgbPixelsIgnoreScientificPaletteAndObserveMutableCollectionCountAndValidity()
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(GeometricImageWindowTests));
        await session.Dispatch(() =>
        {
            var points = Pixels().Points.Select(p => p with { Red = p.X, Green = p.Y, Blue = 0 }).ToList();
            var source = Pixels() with { Kind = AnalysisSeriesKind.Raster, Points = points };
            var plot = new AnalysisPlotControl
            {
                Series = [source],
                PlotOptions = new(HideAxes: true,
                XMinimum: -.5, XMaximum: 1.5, YMinimum: -.5, YMaximum: 1.5)
            };
            var window = new Window { Content = plot, Width = 400, Height = 400 };
            try
            {
                window.Show(); Tick(window);
                using (var bitmap = Draw(window)) AssertColor(bitmap, 300, 100, Colors.Yellow);
                var builds = plot.PixelImageBuildCount;
                ScientificColorMaps.Configure(new() { AnalysisColorMap = "Rainbow" }); Tick(window);
                using (var bitmap = Draw(window)) AssertColor(bitmap, 300, 100, Colors.Yellow);
                Assert.Equal(builds, plot.PixelImageBuildCount);
                points.RemoveAt(3); Tick(window);
                using (var incomplete = Draw(window)) { }
                Assert.Equal(builds, plot.PixelImageBuildCount);
                points.Add(new(1, 1, Red: 0, Green: 0, Blue: 1)); Tick(window);
                using (var bitmap = Draw(window)) AssertColor(bitmap, 300, 100, Colors.Blue);
                Assert.Equal(builds + 1, plot.PixelImageBuildCount);
                points[3] = points[3] with { X = double.NaN }; Tick(window);
                using (var invalid = Draw(window)) { }
                Assert.Equal(builds + 1, plot.PixelImageBuildCount);
            }
            finally { window.Close(); ScientificColorMaps.Configure(new()); }
        }, CancellationToken.None);
    }

    private static AnalysisSeriesDto Pixels() => new("", "",
        [new(0, 0, Value: 0), new(1, 0, Value: .25), new(0, 1, Value: .75), new(1, 1, Value: 1)],
        AnalysisSeriesKind.Heatmap, ValueMinimum: 0, ValueMaximum: 1,
        XQuantity: AnalysisAxisQuantity.Pixel, XUnit: AnalysisAxisUnit.Pixel,
        YQuantity: AnalysisAxisQuantity.Pixel, YUnit: AnalysisAxisUnit.Pixel);

    private static void Tick(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static SkiaSharp.SKBitmap Draw(Window window)
    {
        using var image = new RenderTargetBitmap(new PixelSize((int)window.Width, (int)window.Height), new Vector(96, 96));
        image.Render(window);
        using var stream = new MemoryStream(); image.Save(stream, PngBitmapEncoderOptions.Default);
        return SkiaSharp.SKBitmap.Decode(stream.ToArray());
    }
    private static void AssertColor(SkiaSharp.SKBitmap image, int x, int y, Color expected)
    {
        var pixel = image.GetPixel(x, y);
        Assert.Equal(expected.R, pixel.Red); Assert.Equal(expected.G, pixel.Green); Assert.Equal(expected.B, pixel.Blue);
    }
}
