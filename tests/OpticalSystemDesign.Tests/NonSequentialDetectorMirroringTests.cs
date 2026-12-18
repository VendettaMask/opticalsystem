using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialDetectorMirroringTests
{
    internal const string Prescription = "MODE NSC\nUNIT MM X W\nWAVM 1 .55 1\nPWAV 1\nSURF 1\nTYPE NONSEQCO\n"
        + "NSOH NSC_SRAY 0 0\nNSOP 1.2 .8 -10 0 0 0\nNSOD 1 1\nNSOD 2 1\nNSOD 3 1\nNSOD 4 1\nNSOD 5 0\nNSOD 6 0\nNSOD 7 0\nNSOD 8 1\nNSOD 9 0\n"
        + "NSOH NSC_DETE 0 0\nNSOP 0 0 0 0 0 0 ABSORB\nNSOD 1 4\nNSOD 2 3\nNSOD 3 8\nNSOD 4 6\nNSOD 17 0\n";

    private static NonSequentialDocument Scene(int mode, double tilt = 0, double x = 1.2, double y = .8)
    {
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            LocalCoordinateSystem = new(new(2, -3, 5), RotationYDegrees: tilt),
            Parameters = new DetectorRectangleParameters(8, 6, 8, 6) { Mirroring = (NonSequentialDetectorMirroring)mode }
        };
        var doc = new NonSequentialDocument("mirror control", [new("green", 550, 1, true)], [detector]);
        var k = new Vector3D(.12, .06, 1); k /= k.Length;
        doc.Insert(0, NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            LocalCoordinateSystem = new(doc.ToWorldPoint(detector.Id, new Vector3D(x, y, 0) - k * 10)),
            Parameters = new SourceRayParameters(LocalDirection: doc.ToWorldDirection(detector.Id, k))
        });
        return doc;
    }

    [Theory]
    [InlineData(0, 1, new[] { 29 }, new[] { 28 }, 1.2, .8, 0, 0)]
    [InlineData(1, 1, new[] { 26, 29 }, new[] { 27, 28 }, 0, .8, 1.2, 0)]
    [InlineData(2, 1, new[] { 21, 29 }, new[] { 20, 28 }, 1.2, 0, 0, .8)]
    [InlineData(3, 1, new[] { 18, 21, 26, 29 }, new[] { 19, 20, 27, 28 }, 0, 0, 1.2, .8)]
    [InlineData(4, 2, new[] { 26, 29 }, new[] { 27, 28 }, 0, .8, 1.2, 0)]
    [InlineData(5, 2, new[] { 21, 29 }, new[] { 20, 28 }, 1.2, 0, 0, .8)]
    [InlineData(6, 4, new[] { 18, 21, 26, 29 }, new[] { 19, 20, 27, 28 }, 0, 0, 1.2, .8)]
    public void AllModesProduceAnalyticalSpatialAngularAndMomentResults(int mode, double total, int[] cells, int[] angles,
        double cx, double cy, double rx, double ry)
    {
        foreach (var tilt in new[] { 0, 27d })
        {
            var doc = Scene(mode, tilt); var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
            var frame = Assert.Single(trace.Detectors);
            Assert.Equal(cells, frame.PowerByWavelength[1].Select((p, i) => (p, i)).Where(v => v.p > 0).Select(v => v.i));
            Assert.Equal(angles, frame.AngularPowerByWavelength![1].Select((p, i) => (p, i)).Where(v => v.p > 0).Select(v => v.i));
            foreach (var i in cells) Assert.Equal(total / cells.Length, frame.PowerByWavelength[1][i], 12);
            foreach (var i in angles) Assert.Equal(total / angles.Length, frame.AngularPowerByWavelength[1][i], 12);
            Assert.Equal(cells.Length, frame.HitCountByWavelength![1].Sum());
            Assert.Single(trace.Branches); Assert.Single(trace.Branches[0].Segments);
            Assert.Equal(1, trace.EnergyBalance.DetectorPowerWatts, 12); Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 12);
            Assert.Equal(total, frame.TotalPowerWatts, 12);
            var replay = NonSequentialDetectorReconstruction.Reconstruct(doc, trace.Branches, collectMoments: true).Single();
            Assert.Equal(frame.PowerByWavelength[1], replay.PowerByWavelength[1]);
            var moment = replay.MomentsByWavelength![1]; Assert.Equal(cx, moment.CentroidXMillimeters, 10); Assert.Equal(cy, moment.CentroidYMillimeters, 10);
            Assert.Equal(rx, moment.RmsXMillimeters, 10); Assert.Equal(ry, moment.RmsYMillimeters, 10); Assert.Equal(total, moment.PowerWatts, 12);
        }
    }

    [Theory]
    [InlineData(3, 1)]
    [InlineData(6, 4)]
    public void AxisAndSinglePixelCopiesRemainSeparateSamplesWithoutLosingPower(int mode, double power)
    {
        var doc = Scene(mode, x: 0, y: 0); var detector = doc.Objects.Last();
        doc.Replace(detector.Id, detector with { Parameters = ((DetectorRectangleParameters)detector.Parameters) with { PixelsX = 1, PixelsY = 1 } });
        var frame = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials).Detectors.Single();
        Assert.Equal(power, Assert.Single(frame.PowerByWavelength[1]), 12); Assert.Equal(4, Assert.Single(frame.HitCountByWavelength![1]));
    }

    [Fact]
    public void AngularLimitsDoNotRenormalizeTheMirroredPower()
    {
        var doc = Scene(3); var detector = doc.Objects.Last(); doc.Replace(detector.Id, detector with
        { Parameters = ((DetectorRectangleParameters)detector.Parameters) with { AngularXMinDegrees = 0, AngularYMinDegrees = 0 } });
        var frame = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials).Detectors.Single();
        Assert.Equal(1, frame.TotalPowerWatts, 12); Assert.Equal(.25, frame.AngularPowerByWavelength![1].Sum(), 12);
    }

    [Fact]
    public void CopyingANonabsorbingDetectorDoesNotMultiplyPowerPropagatedToTheNextDetector()
    {
        var doc = Scene(6); var detector = doc.Objects.Last(); doc.Replace(detector.Id, detector with
        { Parameters = ((DetectorRectangleParameters)detector.Parameters) with { Absorb = false } });
        doc.Insert(doc.Objects.Count, NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, 30)), Parameters = new DetectorRectangleParameters(100, 100, 4, 4) });
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        Assert.Equal(4, result.Detectors[0].TotalPowerWatts, 12); Assert.Equal(1, result.Detectors[1].TotalPowerWatts, 12);
        Assert.Single(result.Branches); Assert.Equal(2, result.Branches[0].Segments.Count); Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 12);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    [InlineData(1.5)]
    public void InvalidNativeModesRemainBlocked(double mode)
    {
        var input = Prescription.Replace("NSOD 17 0", FormattableString.Invariant($"NSOD 17 {mode}"));
        var result = ZemaxNonSequentialReader.Parse(input); Assert.False(result.CanApply); Assert.Null(result.Document);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(5, 2)]
    [InlineData(6, 4)]
    public void PolarizedMirrorTransformsStokesInDetectorCoordinatesAndReplays(int mode, int expectedPower)
    {
        var doc = Scene(mode, 27);
        var src = doc.Objects.First();
        doc.Replace(src.Id, src with
        {
            Parameters = ((SourceRayParameters)src.Parameters) with
            { Physics = new(new SystemPolarization(false, .6, .8, 0, 45)) }
        });
        doc.TraceSettings = doc.TraceSettings with { UsePolarization = true };
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var frame = Assert.Single(trace.Detectors); var s = frame.StokesByWavelength![1];
        Assert.Equal(expectedPower, frame.TotalPowerWatts, 12);
        Assert.Equal(1, trace.EnergyBalance.DetectorPowerWatts, 12);
        var cells = Enumerable.Range(0, 48).Where(i => frame.PowerByWavelength[1][i] > 0).ToArray();
        Assert.Equal(mode is 3 or 6 ? 4 : 2, cells.Length);
        Assert.True(Math.Abs(s.U[29]) > .001 && Math.Abs(s.V[29]) > .001);
        foreach (var i in cells)
        {
            var parity = i is 21 or 26 ? -1 : 1;
            Assert.Equal(s.I[29], s.I[i], 14); Assert.Equal(s.Q[29], s.Q[i], 14);
            Assert.Equal(parity * s.U[29], s.U[i], 14); Assert.Equal(parity * s.V[29], s.V[i], 14);
            Assert.Equal(frame.PowerByWavelength[1][i], s.I[i] + s.LongitudinalPowerWatts[i], 14);
        }
        var replay = NonSequentialDetectorReconstruction.Reconstruct(doc, trace.Branches).Single().StokesByWavelength![1];
        Assert.Equal(s.I, replay.I); Assert.Equal(s.Q, replay.Q); Assert.Equal(s.U, replay.U);
        Assert.Equal(s.V, replay.V); Assert.Equal(s.LongitudinalPowerWatts, replay.LongitudinalPowerWatts);
    }

    [Theory]
    [InlineData("coherence")]
    [InlineData("psf")]
    public void UnsupportedActiveFieldSymmetriesAreNotGuessed(string mode)
    {
        var doc = Scene(1); var detector = doc.Objects.Last();
        if (mode == "coherence")
        {
            doc.TraceSettings = doc.TraceSettings with { UsePolarization = true, CoherentDetection = true };
            Assert.Throws<NotSupportedException>(doc.Validate);
            doc.Replace(detector.Id, detector with { Enabled = false }); doc.Validate();
        }
        else Assert.Throws<NotSupportedException>(() => doc.Replace(detector.Id, detector with
        {
            Parameters = ((DetectorRectangleParameters)detector.Parameters) with
            { PsfWavelengthNumber = 1 }
        }));
    }

    [Fact]
    public void ColorDetectorsIgnoreTheirUnusedEleventhSlotInsteadOfStartingPsf()
    {
        var text = Prescription.Replace("NSC_DETE", "NSC_DETC").Replace("NSOD 17 0", "NSOD 11 123\nNSOD 17 3");
        var result = ZemaxNonSequentialReader.Parse(text); Assert.True(result.CanApply, string.Join("\n", result.Diagnostics));
        var p = Assert.IsType<DetectorRectangleParameters>(result.Document!.Objects.Last().Parameters);
        Assert.True(p.RecordColor); Assert.Equal(0, p.PsfWavelengthNumber); Assert.Equal(NonSequentialDetectorMirroring.XYConservePower, p.Mirroring);
        Assert.Contains("NSOD 11 123", System.Text.Encoding.UTF8.GetString(result.OriginalBytes()));
        Assert.Equal(1, new NonSequentialDocumentTracer().Trace(result.Document, Optic.CreateBlank().Materials).Detectors.Single().TotalPowerWatts, 12);
    }

    [Fact]
    public void MirroringPreservesEverySpectralBandAndTheirRelativeDisplayColors()
    {
        var doc = Scene(3); doc.ReplaceWavelengths([new("blue", 450, 1, true), new("red", 650, 1, false)]);
        var source = doc.Objects[0]; doc.Replace(source.Id, source with
        { Parameters = ((SourceRayParameters)source.Parameters) with { WavelengthNumber = 0, AnalysisRayCount = 128 } });
        var frame = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials).Detectors.Single();
        foreach (var wave in frame.PowerByWavelength.Values)
        { Assert.Equal(4, wave.Count(v => v > 0)); Assert.Equal(wave[18], wave[29], 12); }
        var rgb = NonSequentialColorimetry.DetectorRgb(frame, doc);
        foreach (var i in new[] { 18, 21, 26, 29 }) for (var c = 0; c < 3; c++) Assert.Equal(rgb[18 * 3 + c], rgb[i * 3 + c], 12);
    }

    [Fact]
    public async Task NativeEditingUndoProjectVersionAndLegacyDatabaseReplayRetainTheMode()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles(); var input = files.Path("mirror.zmx");
        await File.WriteAllTextAsync(input, Prescription.Replace("NSOD 17 0", "NSOD 17 3"));
        using var app = WorkbenchApplication.Create(); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential); await app.Documents.OpenAsync(input);
        var detector = app.NonSequential.GetDocument().Objects.Last(); var p = (Dto.DetectorRectangleParameters)detector.Parameters;
        Assert.Equal(NonSequentialDetectorMirroring.XYConservePower, p.Mirroring);
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(detector) with { Parameters = p with { Mirroring = NonSequentialDetectorMirroring.XYCopyPower } });
        Assert.True(app.Documents.Undo()); Assert.True(app.Documents.Redo());
        var project = files.Path("mirror.staropt"); await app.Documents.SaveAsync(project); NonSequentialGaussianScatteringTests.RejectDowngrade(project, 62);
        await app.Documents.OpenAsync(project); var core = (await StarOptProjectStore.LoadAsync(project)).NonSequentialDocument!;
        var header = NonSequentialRayDatabaseHeader.Create(core); Assert.Equal(1, header.FormatVersion);
        using var stream = new MemoryStream(); NonSequentialDocumentTraceResult trace;
        using (var writer = new NonSequentialRayDatabaseWriter(stream, header, true))
        { trace = new NonSequentialDocumentTracer().Trace(core, Optic.CreateBlank().Materials, sink: writer); writer.Complete(); }
        stream.Position = 0; using var reader = new NonSequentialRayDatabaseReader(stream, true);
        var reconstructed = NonSequentialDetectorReconstruction.Reconstruct(core, reader.ReadBranches()).Single();
        Assert.Equal(trace.Detectors.Single().PowerByWavelength[1], reconstructed.PowerByWavelength[1]); Assert.Equal(4, reconstructed.TotalPowerWatts, 12);
        await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase, RayDatabasePath: files.Path("mirror.starrdb")));
        var view = app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, DataType: Dto.NonSequentialDetectorDataType.PixelPower));
        Assert.Equal(4, view.Values.Sum(), 12);
        Assert.Equal(NonSequentialDetectorMirroring.XYCopyPower, view.Mirroring);
        Assert.StartsWith("#DetectorMirroring,XYCopyPower", global::OpticalSystemDesign.App.Panels.NonSequentialDetectorDisplay.ExportCsv(view));
    }
}
