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
public sealed class NonSequentialBooleanOpticsPictureTests
{
    [Fact]
    public async Task WorkspaceTracesDrawsAndReopensTheInheritedThreeWavelengthOpticalScene()
    {
        var (initial, a, b, id) = NonSequentialBooleanOpticsTests.Scene(new(.2, 1, true, [new(-1, 0, .3), new(0, 0, .4), new(1, 0, .3)]),
            new([new(1, .8)]));
        var templates = initial.Objects.Take(2).Select(o => o with { Visible = false }).ToArray();
        var solid = initial.FindObject(id) with { LocalCoordinateSystem = CoordinateSystem.Global };
        var sources = Enumerable.Range(1, 3).Select(w => NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        { ReferenceObjectId = id, LocalCoordinateSystem = new(new(.2, .3, -2)), Parameters = new SourceRayParameters(WavelengthNumber: w) }).ToArray();
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { ReferenceObjectId = id, LocalCoordinateSystem = new(new(0, 0, 15)), Parameters = new DetectorRectangleParameters(12, 12, 20, 20) };
        var doc = new NonSequentialDocument("Inherited surface optics", [new("blue", 480, 1, false), new("green", 550, 1, true), new("red", 650, 1, false)],
            [.. sources, .. templates, solid, detector], traceSettings: initial.TraceSettings with { SplitFresnelRays = true });
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("inherited.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank"); await app.Documents.OpenAsync(path); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var session = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync(); Assert.Equal(2.4, session.DetectorPowerWatts, 10);
            var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
            Assert.Equal(3, scene.NonSequentialLayoutResult!.DisplayedSourceCount);
            Assert.Equal(new[] { 480d, 550, 650 }, scene.ThreeDimensional!.Rays.Select(r => r.WavelengthNanometers).Distinct().Order().ToArray());
            var before = app.NonSequential.GetDesignSceneIdentity();
            var parent = app.NonSequential.GetDocument().Objects.Single(o => o.Id == a);
            app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(parent) with { Name = "live optical template" });
            Assert.NotEqual(before, app.NonSequential.GetDesignSceneIdentity()); Assert.True(app.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);
            Assert.True(app.Documents.Undo());
            var saved = files.Path("reopened.staropt"); await app.Documents.SaveAsync(saved); await app.Documents.OpenAsync(saved);
            Assert.Equal(2.4, (await app.NonSequentialAnalysis.PrepareLayoutSessionAsync()).DetectorPowerWatts, 10);
            var model = new OpticSceneControl
            {
                ViewMode = OpticSceneViewMode.ThreeDimensional,
                RenderMode = OpticSceneRenderMode.Transparent,
                FitObjectBounds = true,
                IncludeRayPathsInObjectFit = true,
                RayColorMode = OpticSceneRayColorMode.Wavelength,
                ShowRays = true
            };
            var window = new Window { Width = 1000, Height = 700, Content = model };
            try
            {
                window.Show(); model.Scene = scene; model.ResetView(); model.InvalidateVisual();
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_BOOLEAN_OPTICS_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 700), new Vector(96, 96));
                    bitmap.Render(model); bitmap.Save(Path.Combine(folder, "inherited-native-layout.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
