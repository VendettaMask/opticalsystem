using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialOrbitTests(Xunit.Abstractions.ITestOutputHelper log)
{
    [Fact]
    public async Task ProfileWorkspaceOrbit()
    {
        if (Environment.GetEnvironmentVariable("OPTICAL_ORBIT_PROJECT") is not { } project) return;
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            ThemeApplicationService.Apply(Avalonia.Application.Current!, "Light");
            using var app = WorkbenchApplication.Create("blank");
            await app.Documents.OpenAsync(project);
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
            var output = Environment.GetEnvironmentVariable("OPTICAL_ORBIT_CAPTURE");
            var model = new OpticSceneControl { ViewMode = OpticSceneViewMode.ThreeDimensional, RenderMode = OpticSceneRenderMode.Transparent, FitObjectBounds = true, IncludeRayPathsInObjectFit = true, RayColorMode = OpticSceneRayColorMode.Wavelength, ShowRays = true };
            model.ObjectPicked += (_, _) => { };
            model.Measure(new Size(1000, 720)); model.Arrange(new Rect(0, 0, 1000, 720));
            var yaw = typeof(OpticSceneControl).GetField("_yaw", BindingFlags.Instance | BindingFlags.NonPublic)!;
            using var image = new RenderTargetBitmap(new PixelSize(1000, 720), new Vector(96, 96));
            foreach (var limit in new[] { 200, 800 })
            {
                var scene = await app.Visualization.BuildSceneAsync(new Dto.VisualizationRequestDto(Dto.SceneDimension.ThreeDimensional, NonSequentialDisplayBranchLimit: limit));
                var s = scene.ThreeDimensional!;
                log.WriteLine($"limit={limit} rays={s.Rays.Count} segments={s.Rays.Sum(r => r.Segments.Count)} faces={s.Surfaces.Sum(o => o.Faces.Count)} " + string.Join(", ", s.Surfaces.OrderByDescending(o => o.Faces.Count).Take(6).Select(o => $"#{o.SurfaceNumber}={o.Faces.Count}")) + "\n");
                foreach (var mode in limit == 200 ? new[] { "all", "noRays", "noLargest", "onlyRays", "drag" } : new[] { "all", "drag" })
                {
                    var largest = s.Surfaces.MaxBy(o => o.Faces.Count)!;
                    model.Scene = scene with { ThreeDimensional = s with { Surfaces = mode == "onlyRays" ? [] : mode == "noLargest" ? s.Surfaces.Where(o => o != largest).ToArray() : s.Surfaces } };
                    model.ShowRays = mode != "noRays";
                    foreach (var name in new[] { "_dragging", "_rotating", "_objectDrag" }) typeof(OpticSceneControl).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(model, mode == "drag");
                    List<double> ms = []; List<long> alloc = [];
                    for (int i = -3; i < 12; i++)
                    {
                        yaw.SetValue(model, 0.6 + i * 0.025);
                        var start = GC.GetAllocatedBytesForCurrentThread(); var time = Stopwatch.GetTimestamp();
                        using (var dc = image.CreateDrawingContext()) model.Render(dc);
                        if (i >= 0) { ms.Add(Stopwatch.GetElapsedTime(time).TotalMilliseconds); alloc.Add(GC.GetAllocatedBytesForCurrentThread() - start); }
                    }
                    log.WriteLine($"{mode}: median={ms.Order().ElementAt(6):F2} mean={ms.Average():F2}ms alloc={alloc.Average() / 1e6:F2}MB\n");
                    if (output != null) image.Save(output + $"-{limit}-{mode}.png", PngBitmapEncoderOptions.Default);
                }
            }
        }, CancellationToken.None);
    }
}
