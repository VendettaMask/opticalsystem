using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialAbgScatteringTests(Xunit.Abstractions.ITestOutputHelper output)
{
    internal static string Example => NonSequentialExampleCatalog.Examples.Single(e =>
        e.RelativePath == "Scattering/ABg scattering surface.ZMX").FilePath;

    internal const string Profile = """
        NM ABG-EXAMPLE
        WV 0
        DT 0 0 .01 .015 2
        DT 1 45 .01 .00552 2
        DT 2 70 .01 .001 2
        """;

    private static NonSequentialAbgScattering Model(params NonSequentialAbgRow[] rows) =>
        new("test.dat", new string('a', 64), "Synthetic", .55, 3, rows);

    [Fact]
    public void ProjectedDiskIntegralAndCosineInterpolationPreservePower()
    {
        NonSequentialWavelength[] waves = [new("green", 550, 1, true), new("ir", 1100, 1, false)];
        var model = Model(new(0, .01, .00552, 2), new(90, .04, .5, 0));
        Assert.Equal(Math.PI * .01 * Math.Log(1 + 1 / .00552), model.At(1, 550, waves).Total, 13);
        Assert.Equal(Math.PI * .0025 * Math.Log(1 + 1 / (.00552 * 4)), model.At(1, 1099, waves).Total, 13);
        var s = Math.Sqrt(.5);
        var interpolated = model.At(s, 550, waves);
        Assert.Equal((1 - s) * Math.PI * .01 * Math.Log(1 + 1 / .00552) + s * Math.PI * .04 / 1.5, interpolated.Total, 13);
        var sweep = Model(new(0, .01, .015, 2), new(45, .01, .00552, 2), new(70, .01, .001, 2));
        var at45 = sweep.At(s, 550, waves).Total;
        var at70 = sweep.At(Math.Cos(70 * Math.PI / 180), 550, waves).Total;
        Assert.Equal(.142246259713388, at45, 13);
        var t = (Math.Sin(57.5 * Math.PI / 180) - s) / (Math.Sin(70 * Math.PI / 180) - s);
        Assert.Equal((1 - t) * at45 + t * at70, sweep.At(Math.Cos(57.5 * Math.PI / 180), 550, waves).Total, 13);
        Assert.Equal(at70, sweep.At(0, 550, waves).Total, 13);
        Assert.Throws<InvalidDataException>(() => Model(new NonSequentialAbgRow(0, 1, .1, 2)));
        Assert.Throws<InvalidDataException>(() => Model(new NonSequentialAbgRow(0, .01, -.1, 2)));
        Assert.Throws<InvalidDataException>(() => Model(new NonSequentialAbgRow(0, .01, .1, 8)));
    }

    [Fact]
    public void ObliqueSamplingMatchesIndependentTwoDimensionalDiskQuadrature()
    {
        var h = Math.Sqrt(.5);
        var dist = Model(new NonSequentialAbgRow(45, .01, .00552, 2)).At(h, 550, [new("green", 550, 1, true)]);
        double power = 0, moment = 0, actual = 0;
        const int m = 1024, samples = 65536;
        for (var i = 0; i < m; i++)
            for (var j = 0; j < m; j++)
            {
                var r = Math.Sqrt((i + .5) / m);
                var x = r * Math.Cos((j + .5) * 2 * Math.PI / m);
                var weight = .01 / (.00552 + r * r + h * h - 2 * x * h);
                power += weight;
                moment += weight * x;
            }
        Assert.Equal(power * Math.PI / (m * m), dist.Total, 6);
        var rng = new Random(239);
        for (var i = 0; i < samples; i++)
        {
            var k = dist.Sample(new(h, 0, h), new(0, 0, 1), rng);
            Assert.Equal(1, k.Length, 12);
            Assert.InRange(k.Z, 0, 1);
            actual += k.X;
        }
        Assert.InRange(Math.Abs(actual / samples - moment / power), 0, .006);
    }

    [Fact]
    public void InvalidOrUnresolvedProfileIsBlocking()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var text = ZemaxZmxReader.Decode(File.ReadAllBytes(Example)).Replace("ABG_DATA.DAT", "custom.dat");
        var directory = Path.GetDirectoryName(files.Path("custom.dat"));
        Assert.False(ZemaxNonSequentialReader.Parse(text, assetDirectory: directory).CanApply);
        File.WriteAllText(files.Path("custom.dat"), Profile.Replace("DT 1", "DT 3"));
        Assert.False(ZemaxNonSequentialReader.Parse(text, assetDirectory: directory).CanApply);
        File.WriteAllText(files.Path("custom.dat"), Profile);
        Assert.True(ZemaxNonSequentialReader.Parse(text, assetDirectory: directory).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(text.Replace("ABG-EXAMPLE", "unknown"), assetDirectory: directory).CanApply);
        Assert.False(ZemaxNonSequentialReader.Parse(text.Replace("NSCS 2 0 3 ", "NSCS 2 1 3 "), assetDirectory: directory).CanApply);
    }

    [Fact]
    public async Task ScatterBranchesAreEditableAndTheReopenedSceneRequiresNoExternalCatalog()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var zmx = files.Path("renamed.zmx");
        File.Copy(Example, zmx);
        File.WriteAllText(files.Path("ABG_DATA.DAT"), Profile);
        var read = ZemaxNonSequentialReader.Read(zmx);
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        var doc = read.Document!;
        Assert.True(doc.TraceSettings.TraceSurfaceScattering && doc.TraceSettings.UsePolarization && doc.TraceSettings.SplitFresnelRays);
        var trial = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(RayCountOverride: 1));
        Assert.Equal(7, trial.Branches.Count);
        Assert.Equal(7, trial.Branches.Select(b => b.Id).Distinct().Count());
        var parent = Assert.Single(trial.Branches, b => b.Level == 0);
        Assert.Equal(global::OpticalSystemDesign.Core.Raytrace.NonSequentialTerminationReason.Split, parent.TerminationReason);
        var children = trial.Branches.Where(b => b.Level == 1).ToArray();
        Assert.Equal(6, children.Length);
        Assert.All(children, b => Assert.Equal(parent.Id, b.ParentId));
        var specular = Assert.Single(children, b => b.Segments[0].InteractionKind == RayInteractionKind.Reflected);
        Assert.Equal(7.0696535983031, specular.Segments[1].SegmentLength, 10);
        Assert.Equal(14.999 * Math.Sqrt(2), specular.Segments[1].CumulativeOpticalPathLength, 10);
        var diffuse = children.Where(b => b.Segments[0].InteractionKind == RayInteractionKind.DiffuseReflection).ToArray();
        Assert.Equal(5, diffuse.Length);
        Assert.Equal(.142246259713388, diffuse.Sum(b => b.FinalIntensity) / children.Sum(b => b.FinalIntensity), 12);
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(zmx);
        Assert.True((await app.NonSequentialAnalysis.PrepareLayoutSessionAsync()).BranchCount > 0);
        var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
        Assert.NotEmpty(scene.ThreeDimensional!.Rays);
        Assert.Contains(scene.ThreeDimensional.Surfaces, s => s.SurfaceNumber == 2);
        var mirror = app.NonSequential.GetDocument().Objects[1];
        var profile = mirror.Parameters.AbgScattering!;
        Assert.Equal(5, profile.ScatterRayCount);
        var edit = new NonSequentialAbgScattering(profile.CatalogName, profile.OriginalCatalogSha256, profile.ProfileName,
            profile.ReferenceMicrometers, 7, profile.Rows.Select(r => r with { A = .008 }).ToArray());
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(mirror) with
        { Parameters = mirror.Parameters with { AbgScattering = edit } });
        Assert.True(app.Documents.Undo());
        Assert.Equal(5, app.NonSequential.GetDocument().Objects[1].Parameters.AbgScattering!.ScatterRayCount);
        Assert.True(app.Documents.Redo());
        var path = files.Path("edited.staropt");
        await app.Documents.SaveAsync(path);
        File.WriteAllText(files.Path("ABG_DATA.DAT"), "invalid");
        await app.Documents.OpenAsync(path);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Null(saved.ZemaxSource);
        Assert.Equal(JsonSerializer.Serialize(edit), JsonSerializer.Serialize(saved.Objects[1].Parameters.AbgScattering));
        var replay = new NonSequentialDocumentTracer().Trace(saved, Optic.CreateBlank().Materials, new(RayCountOverride: 1));
        Assert.Equal(8, replay.Branches.Count(b => b.Level == 1));
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 69);
    }

    [Fact]
    public async Task OriginalFullBudgetPowerAndEveryDetectorPixelSurviveRoundTrip()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var evidence = Environment.GetEnvironmentVariable("OPTICAL_ABG_EVIDENCE");
        var source = Example;
        if (string.IsNullOrEmpty(evidence))
        {
            source = files.Path("original.zmx");
            File.Copy(Example, source);
            File.WriteAllText(files.Path("ABG_DATA.DAT"), Profile);
        }
        var read = ZemaxNonSequentialReader.Read(source);
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        var doc = read.Document!;
        var count = NonSequentialDocumentTracer.SourceRayCount(doc);
        Assert.Equal(1_000_000, count);
        NonSequentialDocumentTraceResult Run(NonSequentialDocument scene) => new NonSequentialDocumentTracer()
            .Trace(scene, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        var before = Run(doc);
        Assert.Equal(7_000_000, before.TotalBranchCount);
        Assert.All(before.Detectors, d => Assert.True(d.TotalPowerWatts > 0));
        Assert.Equal(0, before.EnergyBalance.TruncatedPowerWatts);
        Assert.InRange(Math.Abs(1 - before.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        var path = files.Path("original.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var after = Run((await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!);
        Assert.Equal(before.EnergyBalance, after.EnergyBalance);
        Assert.Equal(JsonSerializer.Serialize(before.Detectors), JsonSerializer.Serialize(after.Detectors));
        var report = new
        {
            read.SourceSha256,
            count,
            doc.Objects[1].Parameters.AbgScattering,
            before.TotalBranchCount,
            before.TotalSegmentCount,
            before.EnergyBalance,
            ReopenedEnergy = after.EnergyBalance,
            Detectors = before.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts, d.PixelsX, d.PixelsY, d.PowerByWavelength })
        };
        output.WriteLine(JsonSerializer.Serialize(before.EnergyBalance));
        if (!string.IsNullOrEmpty(evidence))
            File.WriteAllText(Path.Combine(evidence, "workbench.json"), JsonSerializer.Serialize(report));
    }
}
