using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialLambertianPictureTests
{
    [Fact]
    public async Task WorkspaceDrawsRealThreeWavelengthReflectionTransmissionAndScatteringAndReopensIt()
    {
        var initial = NonSequentialLambertianSplitTests.Scene(.4, 8, true);
        var sources = Enumerable.Range(1, 3).Select(w => NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        { LocalCoordinateSystem = new(new(.2, .3, -2)), Parameters = new SourceRayParameters(WavelengthNumber: w) }).ToArray();
        var detectors = new[] { -10d, 10 }.Select(z => NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { Visible = false, LocalCoordinateSystem = new(new(0, 0, z)), Parameters = new DetectorRectangleParameters(1000, 1000, 16, 16, FrontOnly: false) }).ToArray();
        var doc = new NonSequentialDocument("Partial face scattering", [new("blue", 480, 1, false), new("green", 550, 1, true), new("red", 650, 1, false)],
            [.. sources, .. initial.Objects, .. detectors], traceSettings: initial.TraceSettings);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("partial-scatter.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank"); await app.Documents.OpenAsync(path); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var power = (await app.NonSequentialAnalysis.PrepareLayoutSessionAsync()).DetectorPowerWatts;
            Assert.InRange(power, 2.9, 3); // The transmitted paths include actual BK7 bulk absorption.
            var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
            Assert.Equal(3, scene.NonSequentialLayoutResult!.DisplayedSourceCount);
            Assert.Equal(new[] { 480d, 550, 650 }, scene.ThreeDimensional!.Rays.Select(r => r.WavelengthNanometers).Distinct().Order().ToArray());
            var before = app.NonSequential.GetDesignSceneIdentity(); var surface = app.NonSequential.GetDocument().Objects.Single(o => o.Id == initial.Objects[0].Id);
            app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(surface) with
            { Parameters = surface.Parameters with { LambertianSettings = new([new(1, .7, 5)], true) } });
            Assert.NotEqual(before, app.NonSequential.GetDesignSceneIdentity()); Assert.True(app.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);
            Assert.True(app.Documents.Undo()); var saved = files.Path("reopened.staropt");
            await app.Documents.SaveAsync(saved); await app.Documents.OpenAsync(saved);
            Assert.Equal(power, (await app.NonSequentialAnalysis.PrepareLayoutSessionAsync()).DetectorPowerWatts, 10);
            var model = new OpticSceneControl
            {
                ViewMode = OpticSceneViewMode.ThreeDimensional,
                RenderMode = OpticSceneRenderMode.Transparent,
                FitObjectBounds = true,
                IncludeRayPathsInObjectFit = true,
                RayColorMode = OpticSceneRayColorMode.Wavelength,
                ShowRays = true,
                RayLineWidth = 2
            };
            var window = new Window { Width = 1000, Height = 700, Content = model };
            try
            {
                window.Show(); model.Scene = scene; model.ResetView(); model.InvalidateVisual(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                model.Measure(new Size(1000, 700)); model.Arrange(new Rect(0, 0, 1000, 700)); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_LAMBERTIAN_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 700), new Vector(96, 96));
                    bitmap.Render(model); bitmap.Save(Path.Combine(folder, "partial-scattering-native-layout.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
