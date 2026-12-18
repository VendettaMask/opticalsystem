using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Laboratories;
using OpticalSystemDesign.MicroOptics;
using SkiaSharp;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NanoViewportTests
{
    [Theory]
    [InlineData(656, 486, 2)]
    [InlineData(520, 340, 1.5)]
    [InlineData(380, 480, 1)]
    public async Task OrbitKeepsProjectedDiameterAndPivotEvenAfterWheelZoom(int width, int height, double dpi)
    {
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(LaboratoryRibbonTests));
        await session.Dispatch(() =>
        {
            var view = new NanoViewport("3D") { ShowIllumination = false, ShowRegion = false };
            var scene = NanoScene.Example;
            var pillar = NanoStructure.Pillars with
            {
                CountX = 1,
                CountY = 1,
                Radius = 190,
                Z = (scene.SourceZ - scene.Thickness) / 2
            };
            view.ShowScene(scene.Replace(0, pillar), 0, 0, 0);
            var window = new Window { Width = width, Height = height, Content = view };
            void Tick()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }

            // Read the actual selection outline. Its centre is the orbit pivot,
            // and its horizontal diameter is invariant under yaw and tilt.
            (Rect Bounds, int RulerPixels) Measure(string stage)
            {
                Tick();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } output)
                    frame.Save(Path.Combine(output, $"orbit-{width}-{stage}.png"), PngBitmapEncoderOptions.Default);
                using var stream = new MemoryStream();
                frame.Save(stream, PngBitmapEncoderOptions.Default);
                using var pixels = SKBitmap.Decode(stream.ToArray());
                int x0 = pixels.Width, x1 = 0, y0 = pixels.Height, y1 = 0;
                // Exclude the corner axis labels and cube, whose subpixel text
                // rendering also contains orange edge pixels on Windows.
                for (int y = pixels.Height / 4; y < pixels.Height * 3 / 4; y++)
                    for (int x = pixels.Width / 4; x < pixels.Width * 3 / 4; x++)
                    {
                        var p = pixels.GetPixel(x, y);
                        // Include the antialiased gold edge over either glass or white.
                        if (p.Red < 205 || p.Green is < 135 or > 208 || p.Red - p.Blue < 125) continue;
                        x0 = Math.Min(x0, x);
                        x1 = Math.Max(x1, x);
                        y0 = Math.Min(y0, y);
                        y1 = Math.Max(y1, y);
                    }
                Assert.True(x1 > x0 && y1 > y0);
                var bounds = new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
                Assert.InRange(Math.Abs(bounds.Center.X - pixels.Width * .5), 0, 1.5);
                Assert.InRange(Math.Abs(bounds.Center.Y - pixels.Height * .5), 0, 1.5);
                int rulerPixels = 0;
                int rulerY = pixels.Height - (int)(20 * dpi);
                for (int x = (int)(pixels.Width * .68); x < pixels.Width; x++)
                {
                    var p = pixels.GetPixel(x, rulerY);
                    if (p.Red < 57 && p.Green < 79 && p.Blue < 110) rulerPixels++;
                }
                Assert.True(rulerPixels > 20);
                return (bounds, rulerPixels);
            }

            void Drag(Point start, Point end)
            {
                window.MouseMove(start);
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end);
                window.MouseUp(end, MouseButton.Left);
                Tick();
            }

            try
            {
                window.Show();
                window.SetRenderScaling(dpi);
                var home = Measure("home");
                Drag(new(60, 40), new(215, 177));
                var rotated = Measure("rotated");
                Assert.True(Math.Abs(rotated.Bounds.Height - home.Bounds.Height) > 3);
                Assert.InRange(Math.Abs(rotated.Bounds.Width - home.Bounds.Width), 0, 1);
                Assert.Equal(home.RulerPixels, rotated.RulerPixels);
                var center = new Point(width / 2d, height / 2d);
                window.MouseWheel(center, new Vector(0, 4));
                var zoom = Measure("zoom");
                Assert.True(zoom.Bounds.Width > rotated.Bounds.Width * 1.4);
                Drag(new(250, 220), new(70, 32));
                var tilted = Measure("tilted");
                Assert.InRange(Math.Abs(tilted.Bounds.Width - zoom.Bounds.Width), 0, 1);
                Assert.Equal(zoom.RulerPixels, tilted.RulerPixels);
                Assert.True(Math.Abs(tilted.Bounds.Height - zoom.Bounds.Height) > 3);
                var reset = new Point(24, 50);
                Drag(reset, reset);
                Drag(reset, reset);
                Assert.Equal(home, Measure("reset"));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }
}
