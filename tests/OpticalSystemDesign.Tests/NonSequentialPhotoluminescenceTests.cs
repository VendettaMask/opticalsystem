using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class NonSequentialPhotoluminescenceTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential");
    private static readonly string White = Path.Combine(Root, "Phosphors and Fluorescence", "White LED Phosphor.zmx");

    [Fact]
    public void ExtinctionAndQuantumYieldAreIndependentPhysicalInputs()
    {
        var photo = new NonSequentialPhotoluminescence(
            [new(400, 1), new(450, 1), new(500, .5), new(600, 0), new(650, 0)],
            [new(420, 0), new(480, 1), new(520, 2), new(550, 1), new(650, 0)],
            [new(0, .7)], 1e5, 450, 3.1e17);
        Assert.Equal(.08436717746169854, photo.MeanFreePath(450), 14);
        Assert.Equal(2 * photo.MeanFreePath(450), photo.MeanFreePath(500));
        Assert.True(double.IsPositiveInfinity(photo.MeanFreePath(700)));
        var random = new Random(29);
        for (int i = 0; i < 1000; i++)
        {
            var (output, fraction) = photo.Emit(500, random);
            Assert.True(output > 500 && output <= 650);
            Assert.Equal(.7 * 500, fraction * output, 11);
        }
        Assert.Equal((650d, 0d), photo.Emit(650, random));
        Assert.Throws<InvalidDataException>(() => photo.WithMedium(1e5, 625, 1e18));
    }

    [Fact]
    public void OriginalSceneIncludesImportedCadLambertianFaceAndMeasuredSpectralBands()
    {
        var read = ZemaxNonSequentialReader.Read(White);
        Assert.True(read.CanApply, string.Join('\n', read.Diagnostics));
        var doc = read.Document!;
        Assert.Equal(5, doc.Objects.Count);
        foreach (var item in doc.Objects) Assert.NotEmpty(NonSequentialDisplayGeometry.LocalFaces(doc, item));
        Assert.False(doc.Objects[1].Enabled);
        var material = doc.Objects[2].Parameters;
        var photo = material.BulkScatter!.Photoluminescence!;
        Assert.Equal(200, photo.Absorption.Count);
        Assert.Equal(1000, photo.Emission.Count);
        Assert.Equal(1, Assert.Single(photo.QuantumYield).Value);
        Assert.Equal(new NonSequentialLambertianFace(1, 1, 1), Assert.Single(material.LambertianSettings!.Faces));
        var detector = Assert.IsType<DetectorRectangleParameters>(doc.Objects[4].Parameters);
        Assert.Equal(new NonSequentialSpectralRecording(10, 450, 650), detector.SpectralRecording);
        var file = Assert.IsType<SourceFileParameters>(doc.Objects[0].Parameters);
        Assert.Equal(2500000, file.Rows * file.Columns * file.AnalysisRayCount);
        // A deterministic transport control. The full native array is run in the separate evidence probe.
        var emitter = doc.Objects[0];
        doc.Replace(emitter.Id, emitter with { Parameters = file with { Columns = 1, Rows = 1, AnalysisRayCount = 1024 } });
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        var frame = Assert.Single(result.Detectors);
        Assert.True(frame.ContinuousTristimulus?.Sum() > 0);
        var rgb = NonSequentialColorimetry.DetectorRgb(frame, doc);
        Assert.Equal(3 * frame.PixelsX * frame.PixelsY, rgb.Count);
        Assert.Contains(rgb, x => x > 0);
        Assert.NotEqual(rgb.ToArray(), NonSequentialColorimetry.DetectorRgb(frame, doc, 1).ToArray());
        Assert.Equal(10, frame.SpectralPowerWatts!.Count);
        Assert.True(frame.SpectralPowerWatts[1] > 0 && frame.SpectralPowerWatts.Skip(3).Sum() > 0);
        Assert.True(frame.TotalPowerWatts >= frame.SpectralPowerWatts.Sum());
        Assert.Equal(result.EnergyBalance.SourcePowerWatts, result.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Theory]
    [InlineData("_sample_3.ZES", "missing-spectral-file.ZES")]
    [InlineData("0 0 1 1.000000000000E+05", "0 1 1 1.000000000000E+05")]
    [InlineData("40 1 10 0.4500 0.6500 0 0", "40 1 10 0.4500 0.6500 1 0")]
    public void UnsupportedSpectralSettingsRemainBlocking(string before, string after)
    {
        var text = File.ReadAllText(White);
        Assert.Contains(before, text);
        Assert.False(ZemaxNonSequentialReader.Parse(text.Replace(before, after), assetDirectory: Root).CanApply);
    }

    [Fact]
    public async Task DensityAndSpectralRangeCanBeEditedUndoneAndReopened()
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
                await app.Documents.OpenAsync(White);
                Tick();
                var rows = app.NonSequential.GetDocument().Objects;
                Assert.Equal(5, rows.Count);
                Select(rows[2].Id);
                Field("plDensity").Text = "1.55e17";
                Apply();
                Assert.Equal(1.55e17, Density());
                Assert.True(app.Documents.Undo());
                Assert.Equal(3.1e17, Density());
                Assert.True(app.Documents.Redo());
                Select(rows[4].Id);
                Field("spectralMax").Text = "750";
                Apply();
                var saved = files.Path("photons.staropt");
                await app.Documents.SaveAsync(saved);
                NonSequentialGaussianScatteringTests.RejectDowngrade(saved, 85);
                await app.Documents.OpenAsync(saved);
                var reopened = app.NonSequential.GetDocument().Objects;
                Assert.Equal(1.55e17, Density());
                Assert.Equal(750, ((Dto.DetectorRectangleParameters)reopened[4].Parameters).SpectralRecording!.MaximumNanometers);
                var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
                Assert.Equal(5, scene.ThreeDimensional!.Surfaces.Count);
            }
            finally { window.Close(); }
            double Density() => app.NonSequential.GetDocument().Objects[2].Parameters.BulkScatter!.Photoluminescence!.DensityPerCubicCentimeter;
            void Tick() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            void Select(Guid id) { editor.SelectObjects([id]); Tick(); foreach (var e in editor.OpenPropertyControls().OfType<Expander>()) e.IsExpanded = true; Tick(); }
            TextBox Field(string key) => editor.OpenPropertyControls().OfType<TextBox>().Single(c => c.Name == "nsc-field-" + key);
            void Apply() { editor.OpenPropertyControls().OfType<Button>().Single(c => c.Name == "nsc-apply").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Tick(); }
        }, CancellationToken.None);
    }
}
