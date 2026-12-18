using System.Numerics;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialNativeZeroJonesTests
{
    [Fact]
    public void ExactZeroNativeJonesRetainsSavedValuesAndMatchesEveryIndependentObliqueField()
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(NonSequentialPolarDetectorTests.Evidence,
            "native-zero-jones-oblique/native-zero-jones.json")));
        foreach (var row in reference.RootElement.EnumerateArray())
        {
            var requested = row.GetProperty("requested"); var n = row.GetProperty("rays")[0].GetProperty("segments")[0];
            var physics = new NonSequentialSourcePhysics(new(false, 0, requested.GetProperty("jy").GetDouble(), 0, requested.GetProperty("phase").GetDouble()))
            { PositiveTimePhaseConvention = true, ZeroJonesDefaultsToY = true };
            var state = NonSequentialFieldState.Create(new(n.GetProperty("l").GetDouble(), n.GetProperty("m").GetDouble(), n.GetProperty("n").GetDouble()), physics, "control");
            var actual = state.First.Field;
            Complex C(string r, string i) => new(n.GetProperty(r).GetDouble(), -n.GetProperty(i).GetDouble());
            Assert.InRange(Complex.Abs(actual.X - C("exr", "exi")), 0, 1e-12);
            Assert.InRange(Complex.Abs(actual.Y - C("eyr", "eyi")), 0, 1e-12);
            Assert.InRange(Complex.Abs(actual.Z - C("ezr", "ezi")), 0, 1e-12);
            Assert.Equal(requested.GetProperty("jy").GetDouble(), physics.Polarization!.Jy);
        }
        Assert.Throws<ArgumentException>(() => NonSequentialFieldState.Create(new(0, 0, 1), new(new(false, 0, 0)), "self authored zero"));
    }

    [Fact]
    public async Task OriginalSpiralKeepsTheFullSourceBudgetAndEveryEditedDetectorPixelOnReopen()
    {
        var import = ZemaxNonSequentialReader.Read(Path.Combine(NonSequentialPolarDetectorTests.Root,
            "src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX"));
        Assert.True(import.CanApply, string.Join("\n", import.Diagnostics)); var doc = import.Document!;
        var source = Assert.Single(doc.Objects, o => o.Parameters is SourceParameters); var physics = ((SourceParameters)source.Parameters).Physics!;
        Assert.True(physics.ZeroJonesDefaultsToY); Assert.Equal(0, physics.Polarization!.Jx); Assert.Equal(0, physics.Polarization.Jy);
        var original = doc.Clone(); var array = doc.Objects.Single(o => o.Parameters is LensArrayParameters); var a = (LensArrayParameters)array.Parameters;
        doc.Replace(array.Id, array with
        {
            Parameters = new LensArrayParameters(a.TemplateId, a.CountX, 1, 1, default, new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), default,
            ring: a.Ring! with { Radius = 2.1 })
        });
        using var files = new CameraSensorFileTests.TemporaryFiles(); var file = files.Path("spiral-native-jones.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), file);
        NonSequentialGaussianScatteringTests.RejectDowngrade(file, 65);
        var reopened = (await StarOptProjectStore.LoadAsync(file)).NonSequentialDocument!;
        var reports = new List<object>(); var count = NonSequentialDocumentTracer.SourceRayCount(original); Assert.Equal(1_000_000, count);
        NonSequentialDocumentTraceResult Run(string stage, NonSequentialDocument d)
        {
            var work = new NonSequentialTraceWork(); var result = new NonSequentialDocumentTracer().Trace(d, Optic.CreateBlank().Materials,
                new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly) { Work = work });
            Assert.Equal(count, work.LaunchedRays); Assert.InRange(Math.Abs(result.EnergyBalance.SourcePowerWatts - result.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
            reports.Add(new { stage, sourceRays = work.LaunchedRays, energy = result.EnergyBalance, detectors = result.Detectors });
            if (Environment.GetEnvironmentVariable("NSC_POLAR_EVIDENCE") is { Length: > 0 } output)
            { Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "core-spiral-full.json"), JsonSerializer.Serialize(reports)); }
            return result;
        }
        Run("original", original); var edited = Run("edited", doc); var after = Run("reopened", reopened);
        Assert.Equal(JsonSerializer.Serialize(edited.Detectors), JsonSerializer.Serialize(after.Detectors)); Assert.Equal(edited.EnergyBalance, after.EnergyBalance);
        Assert.Equal(NonSequentialSceneHasher.Compute(doc), NonSequentialSceneHasher.Compute(reopened));
        var saved = ((SourceParameters)reopened.FindObject(source.Id).Parameters).Physics!;
        Assert.True(saved.ZeroJonesDefaultsToY); Assert.Equal(0, saved.Polarization!.Jy);
    }
}
