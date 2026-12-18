using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialInactiveDetectorTests
{
    [Fact]
    public async Task ImportedCoatingsFollowPolarizedExecutionWhileOwnIdealCoatingsKeepTheirDefinition()
    {
        var text = "MODE NSC\nUNIT MM X W\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\n"
            + "NSOH NSC_SRAY 0 0\nNSOP 0 0 -10 0 0 0\nNSOD 1 1\nNSOD 2 1\nNSOD 3 1\nNSOD 4 1\nNSOD 6 0\nNSOD 7 0\nNSOD 8 1\n"
            + "NSOH NSC_SLEN 0 0\nNSOP 0 0 0 0 0 0 N-BK7\nNSOD 1 0\nNSOD 2 0\nNSOD 3 2\nNSOD 4 2\nNSOD 5 2\nNSOD 6 0\nNSOD 7 0\nNSOD 8 2\nNSOD 9 2\nNSCS 1 1 I.9\nNSCS 1 2 I.9\n"
            + "NSOH NSC_DETE 0 0\nNSOP 0 0 10 0 0 0 ABSORB\nNSOD 1 10\nNSOD 2 10\nNSOD 3 1\nNSOD 4 1\n";
        var import = ZemaxNonSequentialReader.Parse(text); Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var doc = import.Document!; doc.TraceSettings = doc.TraceSettings with { UseUnpolarizedFresnel = false, ApplyBulkAbsorption = false, SplitFresnelRays = false };
        var source = doc.Objects[0]; doc.Replace(source.Id, source with { Parameters = ((SourceRayParameters)source.Parameters) with { Physics = new(new SystemPolarization(false, 1, 0)) } });
        var lens = doc.Objects[1]; Assert.True(lens.Parameters.IdealCoatings!.RequiresPolarizedTracing);
        double Power(NonSequentialDocument scene) => new NonSequentialDocumentTracer().Trace(scene, Optic.CreateBlank().Materials).Detectors.Single().TotalPowerWatts;
        Assert.Equal(1, Power(doc), 12);
        doc.TraceSettings = doc.TraceSettings with { UsePolarization = true }; Assert.Equal(.81, Power(doc), 12);
        doc.TraceSettings = doc.TraceSettings with { UsePolarization = false };
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("coating-mode.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 63);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!; Assert.Equal(1, Power(reopened), 12);
        Assert.True(reopened.FindObject(lens.Id).Parameters.IdealCoatings!.RequiresPolarizedTracing);
        reopened.Replace(lens.Id, lens with { Parameters = lens.Parameters with { IdealCoatings = new(lens.Parameters.IdealCoatings.Faces) } });
        Assert.Equal(.81, Power(reopened), 12);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryActiveAndInactiveComponentAndMirrorControlMatchesNativeAndReopensExactly(bool polarized)
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation/rechecks/2026-12-06/continuation/detector-controls/native-detector-components.json")));
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var errors = new List<(int Component, int Mirror, double Total, double Pixel)>();
        foreach (var row in reference.RootElement.EnumerateArray().Where(r => r.GetProperty("polarized").GetBoolean() == polarized))
        {
            var flag = row.GetProperty("flag").GetInt32(); var mirror = row.GetProperty("mirroring").GetInt32();
            var k = new Vector3D(.12, .06, 1); k /= k.Length;
            var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            {
                LocalCoordinateSystem = new(new Vector3D(1.2, .8, 0) - 10 * k),
                Parameters = new SourceRayParameters(LocalDirection: k)
                { Physics = new(new SystemPolarization(false, .6, .8, 0, 45)) { PositiveTimePhaseConvention = true } }
            };
            var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            { Parameters = new DetectorRectangleParameters(8, 6, 8, 6) { PolarizationComponent = flag, Mirroring = (NonSequentialDetectorMirroring)mirror } };
            var document = new NonSequentialDocument("inactive field control", [new("green", 550, 1, true)], [source, detector],
                traceSettings: new() { UsePolarization = polarized, CoherentDetection = false });
            var trace = new NonSequentialDocumentTracer().Trace(document, Optic.CreateBlank().Materials);
            var frame = Assert.Single(trace.Detectors); var native = row.GetProperty("pixels").EnumerateArray().Select(x => x.GetDouble()).ToArray();
            Assert.True(row.GetProperty("status").GetProperty("succeeded").GetBoolean());
            Assert.Equal(0, row.GetProperty("status").GetProperty("errors").GetDouble());
            errors.Add((flag, mirror, Math.Abs(frame.TotalPowerWatts - row.GetProperty("power").GetDouble()),
                native.Zip(frame.PowerByWavelength[1], (a, b) => Math.Abs(a - b)).Max()));
            var replay = NonSequentialDetectorReconstruction.Reconstruct(document, trace.Branches).Single();
            Assert.Equal(frame.PowerByWavelength[1], replay.PowerByWavelength[1]);
            var path = files.Path($"component-{flag}-{mirror}-{polarized}.staropt");
            await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: document), path);
            if (polarized && mirror != 0) NonSequentialGaussianScatteringTests.RejectDowngrade(path, 66);
            var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
            Assert.Equal(flag, ((DetectorRectangleParameters)reopened.Objects[1].Parameters).PolarizationComponent);
            Assert.Equal(JsonSerializer.Serialize(trace.Detectors), JsonSerializer.Serialize(new NonSequentialDocumentTracer().Trace(reopened, Optic.CreateBlank().Materials).Detectors));
            if (mirror != 0) { reopened.TraceSettings = reopened.TraceSettings with { CoherentDetection = true }; Assert.Throws<NotSupportedException>(reopened.Validate); }
        }
        Assert.Equal(20, errors.Count);
        Assert.All(errors, error => Assert.InRange(Math.Max(error.Total, error.Pixel), 0, 1e-12));
    }

    [Fact]
    public async Task NativeHiddenDrawingDoesNotDisableTheObjectAndIsEditableAfterReopen()
    {
        var text = NonSequentialDetectorMirroringTests.Prescription + "NSCS 4 0 0 0 2 1 0 0 1 0 0\n";
        var imported = ZemaxNonSequentialReader.Parse(text); Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var document = imported.Document!; var detector = document.Objects.Last(); Assert.False(detector.Visible); Assert.True(detector.Enabled);
        Assert.Equal(1, new NonSequentialDocumentTracer().Trace(document, Optic.CreateBlank().Materials).Detectors.Single().TotalPowerWatts, 12);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("hidden.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: document), path);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.False(reopened.FindObject(detector.Id).Visible); Assert.True(reopened.FindObject(detector.Id).Enabled);
        reopened.Replace(detector.Id, reopened.FindObject(detector.Id) with { Visible = true });
        Assert.Equal(1, new NonSequentialDocumentTracer().Trace(reopened, Optic.CreateBlank().Materials).Detectors.Single().TotalPowerWatts, 12);
    }
}
