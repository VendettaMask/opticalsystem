using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.Application.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialBooleanArrayPictureTests
{
    [Fact]
    public async Task OriginalNineHundredElementArrayOpensDrawsEditsUndoesAndReopensItsActualNativeWorkspace()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var app = WorkbenchApplication.Create("blank"); await app.Documents.OpenAsync(NonSequentialBooleanArrayTests.Original);
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            var doc = app.NonSequential.GetDocument(); var array = doc.Objects.Single(o => o.Parameters is Dto.LensArrayParameters);
            Assert.Equal(900, ((Dto.LensArrayParameters)array.Parameters).Array.Placements.Count);
            var session = await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
            Assert.Equal(0, session.SourcePowerWatts); Assert.Equal(0, session.SegmentCount);
            var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
            Assert.NotEmpty(scene.ThreeDimensional!.Surfaces); Assert.Empty(scene.ThreeDimensional.Rays);
            var before = app.NonSequential.GetDesignSceneIdentity();
            var lens = doc.Objects.Single(o => o.Parameters is Dto.StandardLensParameters);
            app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(lens) with { Z = lens.Z + 2 });
            Assert.NotEqual(before, app.NonSequential.GetDesignSceneIdentity()); Assert.True(app.NonSequentialAnalysis.GetCurrentLayoutSession()!.IsStale);
            Assert.True(app.Documents.Undo()); Assert.Equal(before, app.NonSequential.GetDesignSceneIdentity());
            using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("dense-array.staropt");
            await app.Documents.SaveAsync(path); await app.Documents.OpenAsync(path);
            Assert.Equal(900, ((Dto.LensArrayParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Parameters is Dto.LensArrayParameters).Parameters).Array.Placements.Count);
            Assert.True(((Dto.BooleanSolidParameters)app.NonSequential.GetDocument().Objects.Single(o => o.Parameters is Dto.BooleanSolidParameters).Parameters).Solid.AnalyticCadReconstruction);
            var model = new OpticSceneControl
            {
                ViewMode = OpticSceneViewMode.ThreeDimensional,
                RenderMode = OpticSceneRenderMode.Transparent,
                FitObjectBounds = true,
                IncludeRayPathsInObjectFit = true,
                ShowRays = true
            };
            var window = new Window { Width = 1000, Height = 700, Content = model };
            try
            {
                window.Show(); model.Scene = scene; model.ResetView(); model.InvalidateVisual(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                if (Environment.GetEnvironmentVariable("OPTICAL_NSC_BOOLEAN_ARRAY_EVIDENCE") is { } folder)
                {
                    Directory.CreateDirectory(folder); using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 700), new Vector(96, 96));
                    bitmap.Render(model); bitmap.Save(Path.Combine(folder, "original-900-instance-array.png"), PngBitmapEncoderOptions.Default);
                    File.WriteAllText(Path.Combine(folder, "original-workspace.json"), JsonSerializer.Serialize(new
                    {
                        Original = Path.GetFileName(NonSequentialBooleanArrayTests.Original),
                        Instances = 900,
                        SavedSources = 0,
                        session.SegmentCount,
                        SurfaceGroups = scene.ThreeDimensional.Surfaces.Count,
                        SavedSourceHasNoRays = true,
                        SaveReopen = true,
                        AtomicEditUndo = true
                    }, new JsonSerializerOptions { WriteIndented = true }));
                }
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
