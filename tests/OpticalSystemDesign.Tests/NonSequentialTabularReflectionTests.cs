using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Scattering;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialTabularReflectionTests
{
    private static string Source(bool targeted) => NonSequentialExampleCatalog.Examples.Single(e =>
        e.RelativePath == "Scattering/Tabular BSDF scattering surface" +
            (targeted ? " with Importance Sampling" : "") + ".ZMX").FilePath;

    internal const string Profile = """
        Source Measured
        Symmetry PlaneSymmetrical
        SpectralContent Monochrome
        ScatterType BRDF
        SampleRotation 1
        0
        AngleOfIncidence 2
        0 60
        ScatterAzimuth 3
        0 90 180
        ScatterRadial 2
        0 90
        Monochrome
        DataBegin
        TIS 0.4
        1 1
        1 1
        1 1
        TIS 0.4
        1 1
        1 1
        1 1
        DataEnd
        """;

    [Theory]
    [InlineData(24.75, 0.4)]
    [InlineData(25.30, 0.2)]
    [InlineData(80.35, 0.1)]
    [InlineData(81.1, 0)]
    public void TargetRaysUseTheAbsoluteMeasuredAngularBin(double degrees, double expected)
    {
        const string table = """
            Source Measured
            Symmetry PlaneSymmetrical
            SpectralContent Monochrome
            ScatterType BRDF
            SampleRotation 1
            0
            AngleOfIncidence 1
            0
            ScatterAzimuth 3
            0 90 180
            ScatterRadial 4
            0 20 30 80
            Monochrome
            DataBegin
            TIS 0.25
            1 .4 .2 .1
            1 .4 .2 .1
            1 .4 .2 .1
            DataEnd
            """;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(table)));
        var data = ZemaxBsdfReader.Read(table, "test.bsdf", hash, new(BsdfImportSides.BothDeclaredIdentical, 550, true), default);
        var grid = Assert.IsType<ZemaxBsdfDistribution>(data.Grid);
        var context = new BsdfContext(new(0, 0, 1), new(0, 0, 1), 550);
        var (s, c) = Math.SinCos(degrees * Math.PI / 180);
        Assert.Equal(expected, grid.TargetReflection(context, new(s, 0, c)), 13);
        Assert.Equal(.25, grid.Integrate(context).Total, 13);
    }

    [Fact]
    public async Task NativeReflectionSplitsAfterTheMirrorAndIsSelfContained()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var zmx = files.Path("renamed.zmx");
        var source = File.ReadAllText(Source(false)).Replace("BrownVinyl.bsdf", "reflection.bsdf");
        File.WriteAllText(zmx, source);
        Assert.False(ZemaxNonSequentialReader.Read(zmx).CanApply);
        File.WriteAllText(files.Path("reflection.bsdf"), Profile);
        var read = ZemaxNonSequentialReader.Read(zmx);
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        var doc = read.Document!;
        Assert.Equal(5, doc.Objects[1].SurfaceBsdf!.MirrorScatterRays);
        var trial = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(RayCountOverride: 1));
        Assert.Equal(6, trial.Branches.Count);
        var children = trial.Branches.Where(b => b.Level == 1).ToArray();
        Assert.Equal(5, children.Length);
        Assert.All(children, b => Assert.Equal(RayInteractionKind.DiffuseReflection, b.Segments[0].InteractionKind));
        Assert.Equal(.4 * .9455588614388701, children.Sum(b => b.FinalIntensity), 10);
        Assert.Equal(1, trial.EnergyBalance.AccountedPowerWatts, 12);
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(zmx);
        Assert.True((await app.NonSequentialAnalysis.PrepareLayoutSessionAsync()).BranchCount > 0);
        var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
        Assert.NotEmpty(scene.ThreeDimensional!.Rays);
        Assert.Contains(scene.ThreeDimensional.Surfaces, s => s.SurfaceNumber == 2);
        var mirror = app.NonSequential.GetDocument().Objects[1];
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(mirror) with
            { SurfaceBsdf = mirror.SurfaceBsdf! with { MirrorScatterRays = 7 } });
        Assert.True(app.Documents.Undo());
        Assert.Equal(5, app.NonSequential.GetDocument().Objects[1].SurfaceBsdf!.MirrorScatterRays);
        Assert.True(app.Documents.Redo());
        var path = files.Path("edited.staropt");
        await app.Documents.SaveAsync(path);
        File.WriteAllText(files.Path("reflection.bsdf"), "invalid");
        Assert.False(ZemaxNonSequentialReader.Read(zmx).CanApply);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var replay = new NonSequentialDocumentTracer().Trace(saved, Optic.CreateBlank().Materials, new(RayCountOverride: 1));
        Assert.Equal(7, replay.Branches.Count(b => b.Level == 1));
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 70);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMirrorDetectorSurvivesReopen(bool targeted)
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var evidence = Environment.GetEnvironmentVariable("OPTICAL_TABULAR_EVIDENCE");
        var source = Source(targeted);
        if (string.IsNullOrEmpty(evidence))
        {
            source = files.Path("detector.zmx");
            File.WriteAllText(source, File.ReadAllText(Source(targeted)).Replace("BrownVinyl.bsdf", "table.bsdf"));
            File.WriteAllText(files.Path("table.bsdf"), Profile);
        }
        var read = ZemaxNonSequentialReader.Read(source);
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        var doc = read.Document!;
        Assert.Equal(1_000_000, NonSequentialDocumentTracer.SourceRayCount(doc));
        NonSequentialDocumentTraceResult Run(NonSequentialDocument scene) => new NonSequentialDocumentTracer()
            .Trace(scene, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        var before = Run(doc);
        Assert.Equal(targeted ? 7_000_000 : 6_000_000, before.TotalBranchCount);
        Assert.Equal(targeted ? 3 : 1, before.Detectors.Count);
        Assert.All(before.Detectors, detector => Assert.True(detector.TotalPowerWatts > 0));
        if (targeted) Assert.True(before.EnergyBalance.TruncatedPowerWatts > 0);
        else Assert.Equal(0, before.EnergyBalance.TruncatedPowerWatts);
        Assert.InRange(Math.Abs(1 - before.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        var path = files.Path("original.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var after = Run((await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!);
        Assert.Equal(before.EnergyBalance, after.EnergyBalance);
        Assert.Equal(JsonSerializer.Serialize(before.Detectors), JsonSerializer.Serialize(after.Detectors));
        if (!string.IsNullOrEmpty(evidence))
            await File.WriteAllTextAsync(Path.Combine(evidence, targeted ? "core-importance.json" : "core.json"),
                JsonSerializer.Serialize(new { before.TotalBranchCount, before.EnergyBalance, before.Detectors }));
    }
}
