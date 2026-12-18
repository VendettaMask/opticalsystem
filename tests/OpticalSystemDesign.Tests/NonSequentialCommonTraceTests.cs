using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialCommonTraceTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(-1, .2, 550, -.11)]
    [InlineData(0, .2, 550, 0)]
    [InlineData(1, .2, 550, .11)]
    [InlineData(1, .2, 650, .13)]
    [InlineData(2, .2, 550, .22)]
    [InlineData(1, 5, 550, 0)]
    public void ConstantGroovesFollowTheVectorGratingEquationAndNonpropagatingOrderFallback(int order, double density, double wave, double y)
    {
        var grating = new NonSequentialRuledGrating(density, order);
        foreach (var reflect in new[] { false, true })
        {
            var (k, path) = grating.Diffract(new(0, 0, 1), new(0, 0, 1), .7, wave, 1, 1, order, reflect);
            Assert.Equal(y, k.Y, 12); Assert.Equal((reflect ? -1 : 1) * Math.Sqrt(1 - y * y), k.Z, 12);
            Assert.Equal(y * .7, path, 12);
        }
    }

    private static NonSequentialDocument Scene(bool polarized = false, bool coherent = false, int pixels = 20)
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        { LocalCoordinateSystem = new(new(0, .7, -5)), Parameters = new SourceRayParameters() };
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Parameters = new StandardLensParameters(0, 0, 0, 0, 1, 4, "Air")
            { Grating = new(.2, 1, true, [new(-1, 0, .25), new(0, 0, .5), new(1, 0, .25)]) }
        };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, 12)), Parameters = new DetectorRectangleParameters(10, 10, pixels, pixels) };
        return new("diffracted scene", [new("green", 550, 1, true)], [source, lens, detector],
            traceSettings: new(UsePolarization: polarized, CoherentDetection: coherent) { UseUnpolarizedFresnel = false });
    }

    [Fact]
    public void MultipleOrdersPreservePowerAndScalarPhaseAndReplayEveryChildOnce()
    {
        var doc = Scene(true, true); var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        Assert.Equal(4, trace.TotalBranchCount); Assert.Equal(4, trace.Branches.Select(b => b.Id).Distinct().Count());
        Assert.Equal(1, trace.EnergyBalance.DetectorPowerWatts, 12);
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
        var children = trace.Branches.Where(b => b.TerminationReason == global::OpticalSystemDesign.Core.Raytrace.NonSequentialTerminationReason.DetectorHit).ToArray(); Assert.Equal(3, children.Length);
        var directions = children.Select(b => b.Segments[0].OutgoingDirection.Y).Order().ToArray();
        for (var i = 0; i < 3; i++) Assert.Equal(new[] { -.11, 0, .11 }[i], directions[i], 12);
        var frame = trace.Detectors.Single(); var replay = NonSequentialDetectorReconstruction.Reconstruct(doc, trace.Branches).Single();
        Assert.Equal(frame.PowerByWavelength[1], replay.PowerByWavelength[1]);
        Assert.Equal(frame.CoherentByWavelength![1].RawPowerWatts, replay.CoherentByWavelength![1].RawPowerWatts);
        Assert.Equal(1, frame.TotalPowerWatts, 12);
    }

    [Fact]
    public void IdealFilmsApplyToOrdinaryLensFacesAndTablesRemainRelativeToEachOpticalChannel()
    {
        var doc = Scene(true); var lens = doc.Objects[1];
        doc.Replace(lens.Id, lens with
        {
            Parameters = ((StandardLensParameters)lens.Parameters) with
            { IdealCoatings = new([new(1, .8)]), Grating = new(.2, 1, true, [new(-1, .1, .2), new(0, .1, .2), new(1, .1, .2)]) }
        });
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        Assert.Equal(.48, trace.EnergyBalance.DetectorPowerWatts, 12); Assert.Equal(.46, trace.EnergyBalance.AbsorbedPowerWatts, 12);
        Assert.Equal(.06, trace.EnergyBalance.EscapedPowerWatts, 12); Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(90)]
    public void GratingClockingCannotCreateArtificialJonesLossAtNormalIncidence(double clock)
    {
        var doc = Scene(true); var lens = doc.Objects[1]; doc.Replace(lens.Id, lens with { LocalCoordinateSystem = new(new(), RotationZDegrees: clock) });
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        Assert.Equal(1, result.Detectors.Single().TotalPowerWatts, 12); Assert.InRange(result.EnergyBalance.AbsorbedPowerWatts, 0, 1e-12);
        var s = result.Detectors.Single().StokesByWavelength![1]; Assert.Equal(1, s.I.Sum() + s.LongitudinalPowerWatts.Sum(), 12);
    }

    [Fact]
    public void SparseStokesMatchDenseCoherentStokesAndSnapshotsAreIndependent()
    {
        var sparse = Scene(true); var dense = Scene(true, true); var registry = Optic.CreateBlank().Materials;
        var a = new NonSequentialDocumentTracer().Trace(sparse, registry); var b = new NonSequentialDocumentTracer().Trace(dense, registry);
        var sa = a.Detectors.Single().StokesByWavelength![1]; var sb = b.Detectors.Single().StokesByWavelength![1];
        Assert.Equal(sb.I, sa.I); Assert.Equal(sb.Q, sa.Q); Assert.Equal(sb.U, sa.U); Assert.Equal(sb.V, sa.V);
        var collector = new NonSequentialDetectorCollector(sparse);
        foreach (var branch in a.Branches) collector.OnBranch(branch);
        var first = collector.Snapshot().Single().StokesByWavelength![1].I;
        foreach (var branch in a.Branches) collector.OnBranch(branch);
        Assert.Equal(sa.I.Sum(), first.Sum(), 12); Assert.Equal(2 * sa.I.Sum(), collector.Snapshot().Single().StokesByWavelength![1].I.Sum(), 12);
        Assert.Equal(1, sa.I.Sum() + sa.LongitudinalPowerWatts.Sum(), 12);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroovePhaseIsIndependentOfTemporalPhaseWavelengthAndDoesNotChangeGeometricOpl(bool scalar)
    {
        var doc = Scene(!scalar, !scalar); var source = doc.Objects[0]; var lens = doc.Objects[1];
        doc.Replace(source.Id, source with
        {
            LocalCoordinateSystem = new(new(0, .713, -5)),
            Parameters = ((SourceRayParameters)source.Parameters) with
            { Physics = new(new global::OpticalSystemDesign.Core.Rays.SystemPolarization(false, 1, 0)) { CoherenceLengthMillimeters = 10 } }
        });
        doc.Replace(lens.Id, lens with { Parameters = ((StandardLensParameters)lens.Parameters) with { Grating = new(.2, 1) } });
        if (scalar) { var detector = doc.Objects.Last(); doc.Replace(detector.Id, detector with { Parameters = ((DetectorRectangleParameters)detector.Parameters) with { PsfWavelengthNumber = 1 } }); }
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var path = trace.Branches.Single(b => b.TerminationReason == global::OpticalSystemDesign.Core.Raytrace.NonSequentialTerminationReason.DetectorHit).Segments;
        var front = path.First(s => s.ObjectId == lens.Id && s.FaceNumber == 1); var back = path.First(s => s.ObjectId == lens.Id && s.FaceNumber == 2);
        var physical = back.CumulativeOpticalPathLength - front.CumulativeOpticalPathLength;
        Assert.Equal(back.SegmentLength, physical, 11); Assert.True(physical > 0);
        var wavelength = scalar ? back.GeometricPhase!.WavelengthNanometers : back.IncidentField!.State.PhaseWavelengthNanometers!.Value;
        var expected = System.Numerics.Complex.FromPolarCoordinates(1, 2 * Math.PI * Math.IEEERemainder(physical / (wavelength * 1e-6) + .2 * 1000 * .713, 1));
        var actual = scalar ? System.Numerics.Complex.FromPolarCoordinates(1, back.GeometricPhase!.PhaseRadians - front.GeometricPhase!.PhaseRadians)
            : back.IncidentField!.State.First.Field.X / front.IncidentField!.State.First.Field.X;
        Assert.InRange((actual - expected).Magnitude, 0, 1e-8);
    }

    [Fact]
    public void SparseStorageRetainsTheExistingCapAndCoherentDenseGuards()
    {
        var sparse = Scene(true, pixels: 900); sparse.Validate();
        Assert.True(NonSequentialFieldBudget.NumericSlots(sparse) > NonSequentialDocument.MaximumDetectorPixelWavelengths);
        var trace = new NonSequentialDocumentTracer().Trace(sparse, Optic.CreateBlank().Materials);
        Assert.Equal(1, trace.Detectors.Single().TotalPowerWatts, 12);
        Assert.Throws<InvalidOperationException>(() => Scene(true, true, pixels: 900));
        var budget = new NonSequentialStokesStorage(sparse);
        var remaining = (NonSequentialDocument.MaximumDetectorPixelWavelengths - NonSequentialFieldBudget.ScalarSlots(sparse)) / 20;
        for (long i = 0; i < remaining; i++) budget.ReserveCell();
        Assert.Throws<InvalidOperationException>(budget.ReserveCell);
    }

    [Theory]
    [InlineData("Colorimetry/Example 3 Grating Splits up Color.ZMX")]
    [InlineData("Diffractives/Diffraction grating fringes.zmx")]
    [InlineData("Ray splitting/Ronchi test.zmx")]
    [InlineData("Scattering/Bulk scatter.ZMX")]
    public void OriginalFilesCompleteTheirSavedRayCountsWithClosedPowerLedgers(string relative)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", relative);
        var import = ZemaxNonSequentialReader.Read(path); Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        var doc = import.Document!; var expected = NonSequentialDocumentTracer.SourceRayCount(doc);
        var progress = new SavedCountProgress();
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
            new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly) { Progress = progress });
        output.WriteLine(JsonSerializer.Serialize(new
        {
            File = relative,
            SourceRays = expected,
            trace.TotalBranchCount,
            trace.TotalSegmentCount,
            trace.EnergyBalance,
            DetectorFrames = trace.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts })
        }));
        Assert.Equal(expected, progress.Last!.LaunchedRays); Assert.True(trace.Detectors.Sum(d => d.TotalPowerWatts) > 0);
        Assert.InRange(Math.Abs(trace.EnergyBalance.SourcePowerWatts + trace.EnergyBalance.DeclaredPowerGainWatts - trace.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
    }

    private sealed class SavedCountProgress : IProgress<NonSequentialTraceProgress>
    { public NonSequentialTraceProgress? Last; public void Report(NonSequentialTraceProgress value) => Last = value; }
}
