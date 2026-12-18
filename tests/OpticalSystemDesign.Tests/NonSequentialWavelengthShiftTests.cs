using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialWavelengthShiftTests
{
    private const string Table = """
        TABLE TWO-LINES
        ANGL 0
        WAVE 0.45 1 1 0 0 0 0 0 0
        WAVE 0.65 0 0 1 1 0 0 0 0
        """;

    private static string MakeFixture(CameraSensorFileTests.TemporaryFiles files, string table = Table)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Phosphors and Fluorescence",
            "Fluorescence Example using Waveshift.ZMX");
        var target = files.Path("renamed.zmx");
        File.WriteAllText(target, File.ReadAllText(source).Replace("BEAMSPLIT", "TWO-LINES"), System.Text.Encoding.Unicode);
        File.WriteAllText(files.Path("COATING.DAT"), table);
        return target;
    }

    [Fact]
    public void PortableCoatingCatalogIsResolvedWithoutReadingRayFilesAndLocalDataTakesPrecedence()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var original = MakeFixture(files);
        var directory = Directory.CreateDirectory(files.Path("Samples/Nested"));
        var input = Path.Combine(directory.FullName, "portable.zmx");
        File.Copy(original, input);
        var coatings = Directory.CreateDirectory(files.Path("Coatings"));
        var rays = Directory.CreateDirectory(files.Path("Samples/Objects/Sources/Source Files"));
        File.WriteAllText(Path.Combine(rays.FullName, "COATING.DAT"), "COAT UNKNOWN");
        File.WriteAllText(files.Path("COATING.DAT"), "COAT UNKNOWN");
        File.WriteAllText(Path.Combine(coatings.FullName, "coating.dat"), Table);
        var loaded = ZemaxNonSequentialReader.Read(input);
        Assert.True(loaded.CanApply, string.Join('\n', loaded.Diagnostics));
        File.WriteAllText(Path.Combine(directory.FullName, "COATING.DAT"), "COAT UNKNOWN");
        Assert.False(ZemaxNonSequentialReader.Read(input).CanApply);
    }

    [Theory]
    [InlineData(NonSequentialBulkScatterMode.Many)]
    [InlineData(NonSequentialBulkScatterMode.Once)]
    [InlineData(NonSequentialBulkScatterMode.Never)]
    public void NativeModeControlsFreeFlightAndEachConversionConservesPhotons(NonSequentialBulkScatterMode mode)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = MakeFixture(files, Table + "\n" + Table);
        var raw = File.ReadAllText(path).Replace("0 1 1\r\n  NSCS 7 1", $"0 1 {(int)mode}\r\n  NSCS 7 1");
        var import = ZemaxNonSequentialReader.Parse(raw, assetDirectory: Path.GetDirectoryName(path));
        Assert.True(import.CanApply, string.Join('\n', import.Diagnostics));
        var doc = import.Document!;
        var source = doc.Objects[0];
        var parameters = Assert.IsType<SourceEllipseParameters>(source.Parameters);
        Assert.Equal(mode, parameters.Physics!.BulkScatterMode);
        doc.Replace(source.Id, source with { Parameters = parameters with { AnalysisRayCount = 512 } });
        var volume = doc.Objects[1];
        doc.Replace(volume.Id, volume with
        {
            Parameters = volume.Parameters with
            { BulkScatter = volume.Parameters.BulkScatter! with { MeanFreePathMillimeters = .15, ConeHalfAngleDegrees = 0 } }
        });
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(MaximumRetainedBranches: 10000));
        var hits = result.Branches.Where(b => b.TerminationReason == NonSequentialTerminationReason.DetectorHit).ToArray();
        Assert.Equal(512, hits.Length);
        var counts = hits.Select(r => r.Segments.Count(s => s.InteractionKind == RayInteractionKind.VolumeScattered)).ToArray();
        Assert.Equal(mode == NonSequentialBulkScatterMode.Many, counts.Any(n => n > 1));
        Assert.Equal(mode != NonSequentialBulkScatterMode.Never, counts.Any(n => n > 0));
        for (int j = 0; j < hits.Length; ++j)
        {
            var branch = hits[j]; var changed = counts[j] > 0;
            Assert.Equal(doc.Objects[changed ? 3 : 4].Id, branch.Segments[^1].ObjectId);
            Assert.Equal(changed ? 650 : 450, branch.WavelengthNanometers);
            Assert.Equal(changed ? 450d / 650 : 1, branch.FinalIntensity * 512, 12);
            Assert.Equal(450, branch.Segments[0].WavelengthNanometers);
            if (changed) Assert.Equal(450, branch.Segments.First(s => s.InteractionKind == RayInteractionKind.VolumeScattered).WavelengthNanometers);
        }
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 11);
        Assert.InRange(result.EnergyBalance.TruncatedPowerWatts, 0, 1e-25);
    }

    [Theory]
    [InlineData("ANGL 0", "ANGL 60")]
    [InlineData("1 1 0 0", "1 0 0 0")]
    [InlineData("0.65", "0.64")]
    [InlineData("1 1 0 0", "1 1 1 1")]
    public void UnverifiedCoatingNeverBecomesBareGlass(string from, string to)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        Assert.False(ZemaxNonSequentialReader.Read(MakeFixture(files, Table.Replace(from, to))).CanApply);
    }

    [Fact]
    public async Task EditorRoundTripPreservesSourceModeShiftFaceAndGeometry()
    {
        using var ui = SafeHeadlessUnitTestSession.StartNew(typeof(global::OpticalSystemDesign.App.App));
        await ui.Dispatch(async () =>
        {
            using var files = new CameraSensorFileTests.TemporaryFiles();
            using var app = WorkbenchApplication.Create();
            app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
            using var editor = new NonSequentialObjectEditorPanel(app.NonSequential, app.Events);
            var window = new Window { Width = 1400, Height = 1500, Content = editor };
            try
            {
                window.Show();
                await app.Documents.OpenAsync(MakeFixture(files));
                Tick();
                var rows = app.NonSequential.GetDocument().Objects;
                Assert.NotNull(rows[1].Parameters.BulkScatter?.WavelengthShift);
                Select(rows[1].Id);
                Assert.Equal("2", Field("shiftTo").Text);
                Field("bulkMeanPath").Text = "0.75";
                Apply();
                Assert.Equal(.75, app.NonSequential.GetDocument().Objects[1].Parameters.BulkScatter!.MeanFreePathMillimeters);
                Assert.True(app.Documents.Undo());
                Assert.Equal(.5, app.NonSequential.GetDocument().Objects[1].Parameters.BulkScatter!.MeanFreePathMillimeters);
                Assert.True(app.Documents.Redo());
                Select(rows[2].Id);
                Field("tableT0").Text = "0.2";
                Apply();
                var saved = files.Path("converted.staropt");
                await app.Documents.SaveAsync(saved);
                NonSequentialGaussianScatteringTests.RejectDowngrade(saved, 83);
                await app.Documents.OpenAsync(saved);
                var reopened = app.NonSequential.GetDocument().Objects;
                Assert.Equal(NonSequentialBulkScatterMode.Once, ((Dto.SourceParameters)reopened[0].Parameters).Physics!.BulkScatterMode);
                var scatter = reopened[1].Parameters.BulkScatter!;
                Assert.Equal(.75, scatter.MeanFreePathMillimeters);
                Assert.Equal(new NonSequentialWavelengthShift(1, 2, 1), scatter.WavelengthShift);
                var coating = ((Dto.BoxParameters)reopened[2].Parameters).SpectralCoating!;
                Assert.Equal(.2, coating.Samples[0].Transmittance);
                Assert.Equal(1, coating.Samples[1].Transmittance);
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                Assert.Equal(5, scene.ThreeDimensional!.Surfaces.Count);
            }
            finally { window.Close(); }
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            void Select(Guid id) { editor.SelectObjects([id]); Tick(); foreach (var e in editor.OpenPropertyControls().OfType<Expander>()) e.IsExpanded = true; Tick(); }
            TextBox Field(string key)
            {
                var fields = editor.OpenPropertyControls().OfType<TextBox>().ToArray();
                Assert.True(fields.Any(c => c.Name == "nsc-field-" + key), key + " missing from " + string.Join(", ", fields.Select(c => c.Name)));
                return fields.Single(c => c.Name == "nsc-field-" + key);
            }
            void Apply() { editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
        }, CancellationToken.None);
    }
}
