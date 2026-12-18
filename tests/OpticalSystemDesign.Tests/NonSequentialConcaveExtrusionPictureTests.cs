using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialConcaveExtrusionPictureTests
{
    [Fact]
    public async Task NativeWorkspaceDisplaysTheActualConcaveMeshAndTracedGapAndGlassPaths()
    {
        const string contour = "-3 -3\n3 -3\n3 -1\n-1 -1\n-1 1\n3 1\n3 3\n-3 3\n0 0\n0 0";
        var imported = NonSequentialConcaveExtrusionTests.Import(contour, material: "N-BK7");
        Assert.True(imported.CanApply); var prism = imported.Document!.Objects.Single();
        var sources = new[] { -2d, 0d }.Select(x => NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        { LocalCoordinateSystem = new(new(x, 0, -2)), Parameters = new SourceRayParameters(LayoutRayCount: 1, AnalysisRayCount: 1) }).ToArray();
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, 4)), Parameters = new DetectorRectangleParameters(8, 8, 16, 16) };
        var doc = new NonSequentialDocument("Concave extrusion", imported.Document.Wavelengths, [.. sources, prism, detector],
            meshAssets: imported.Document.MeshAssets, traceSettings: new() { SplitFresnelRays = false, UseUnpolarizedFresnel = false });
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("concave.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank"); await app.Documents.OpenAsync(path);
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var session = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
            var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
            Assert.Equal(2, session.BranchCount); Assert.Equal(4, session.SegmentCount);
            Assert.Equal(2, scene.ThreeDimensional!.Rays.Count);
            Assert.Equal(new[] { 1, 3 }, scene.ThreeDimensional.Rays.Select(r => r.Segments.Count).Order().ToArray());
            var model = new OpticSceneControl
            {
                ViewMode = OpticSceneViewMode.ThreeDimensional,
                RenderMode = OpticSceneRenderMode.Transparent,
                FitObjectBounds = true,
                IncludeRayPathsInObjectFit = true,
                RayColorMode = OpticSceneRayColorMode.Wavelength,
                ShowRays = true
            };
            var window = new Window { Width = 900, Height = 650, Content = model };
            try
            {
                window.Show(); model.Scene = scene; model.ResetView(); model.InvalidateVisual();
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_EXTRUSION_EVIDENCE") is { } directory)
                {
                    Directory.CreateDirectory(directory);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(900, 650), new Vector(96, 96));
                    bitmap.Render(model); bitmap.Save(Path.Combine(directory, "concave-native-layout.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
