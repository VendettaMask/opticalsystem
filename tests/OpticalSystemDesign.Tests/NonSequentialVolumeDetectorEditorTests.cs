using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialVolumeDetectorEditorTests
{
    [Fact]
    public async Task DetectorServiceReplaysAbsorptionAndArrivalPowerIndependentlyByLayer()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            LocalCoordinateSystem = new(new(0, 0, -2)),
            Parameters = new SourceRayParameters(LocalDirection: new(0, 0, 1))
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorVolume) with
        { Parameters = new DetectorVolumeParameters(1, 1, 1, 3, 3, 2) };
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            ContainingObjectId = detector.Id,
            LocalCoordinateSystem = new(new(0, 0, -1)),
            Parameters = new StandardLensParameters(0, 0, 0, 0, 2, .9, "SCHOTT:BK7")
        };
        var doc = new NonSequentialDocument("volume", [new("green", 550, 1, true)], [source, detector, lens],
            traceSettings: new(SplitFresnelRays: false) { UseUnpolarizedFresnel = false });
        var path = files.Path("layers.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        using var app = WorkbenchApplication.Create();
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(path);
        await app.NonSequentialAnalysis.TraceAsync(new(RayDatabasePath: files.Path("layers.starrdb")));
        Dto.NonSequentialDetectorViewDto View(int layer, Dto.NonSequentialDetectorDataType type) =>
            app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, DataType: type) { VolumeSlice = layer });
        var transmission = Math.Pow(.996, 1d / 25);
        var first = View(1, Dto.NonSequentialDetectorDataType.VolumeAbsorption);
        Assert.Equal(Dto.NonSequentialDetectorDataType.VolumeAbsorption, first.DataType);
        Assert.Equal(1 - transmission, first.Values[4], 13);
        Assert.Equal(first.Values[4], first.Statistics.TotalPowerWatts, 13);
        Assert.Equal(1 - transmission * transmission, View(0, first.DataType).Values[4], 13);
        Assert.Equal(2, View(0, Dto.NonSequentialDetectorDataType.HitCount).Values[4]);
        Assert.Equal(transmission, View(2, Dto.NonSequentialDetectorDataType.PixelPower).Values[4], 13);
        Assert.Throws<ArgumentOutOfRangeException>(() => View(3, first.DataType));
    }

    [Fact]
    public async Task FlashLampVolumeAndShellAreEditableAndKeepTheFullSceneOnReopen()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            await app.Documents.OpenAsync(Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential",
                "Miscellaneous", "Voxel detector for flash lamp pumping.ZMX"));
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 950, Content = editor };
            try
            {
                void Tick()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                }
                void Apply(int n, string field, string value)
                {
                    editor.SelectObjects([app.NonSequential.GetDocument().Objects[n - 1].Id]);
                    Tick();
                    editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + field).Text = value;
                    editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply")
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Tick();
                }
                Dto.DetectorVolumeParameters Detector() => Assert.IsType<Dto.DetectorVolumeParameters>(
                    app.NonSequential.GetDocument().Objects[4].Parameters);
                Dto.CylindricalSurfaceParameters Mirror() => Assert.IsType<Dto.CylindricalSurfaceParameters>(
                    app.NonSequential.GetDocument().Objects[2].Parameters);
                window.Show();
                Tick();
                Assert.True(Mirror().Surface.CurvedAlongX);
                Assert.Equal(1.2, Detector().Volume.HalfWidthX);
                Apply(5, "pixelsZ", "0");
                Assert.Equal(25, Detector().Volume.PixelsZ);
                editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-revert")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Tick();
                Apply(5, "ax", "1.4");
                Assert.Equal(1.4, Detector().Volume.HalfWidthX);
                Apply(3, "radius", "-2.1");
                Assert.Equal(-2.1, Mirror().Surface.Radius);
                Assert.True(app.Documents.Undo());
                Assert.Equal(-2, Mirror().Surface.Radius);
                Assert.True(app.Documents.Redo());
                var saved = files.Path("volume.staropt");
                await app.Documents.SaveAsync(saved);
                NonSequentialGaussianScatteringTests.RejectDowngrade(saved, 81);
                await app.Documents.OpenAsync(saved);
                Assert.Equal(1.4, Detector().Volume.HalfWidthX);
                Assert.Equal(-2.1, Mirror().Surface.Radius);
                Assert.True(Mirror().Surface.CurvedAlongX);
                var scene = (await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional)).ThreeDimensional!;
                Assert.Equal(6, scene.Surfaces.Count);
                Assert.All(scene.Surfaces, surface => Assert.NotEmpty(surface.Faces));
                Assert.Equal(Dto.SceneSurfaceRenderRole.Detector, scene.Surfaces[4].RenderRole);
                using var viewer = new NonSequentialDetectorViewerPanel(app.NonSequential, app.NonSequentialAnalysis);
                window.Content = viewer;
                Tick();
                viewer.OpenDetectorSettings();
                var layer = viewer.GetVisualDescendants().OfType<NumericUpDown>()
                    .Single(c => AutomationProperties.GetAutomationId(c) == "nsc-detector-volume-layer");
                Assert.True(layer.IsVisible);
                Assert.Equal(25m, layer.Maximum);
                Assert.Contains(viewer.GetVisualDescendants().OfType<ComboBox>(),
                    c => c.Items.Contains(Dto.NonSequentialDetectorDataType.VolumeAbsorption));
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
