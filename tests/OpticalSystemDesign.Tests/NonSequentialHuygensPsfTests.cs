using System.Numerics;
using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialHuygensPsfTests(Xunit.Abstractions.ITestOutputHelper output)
{
    internal static string Example => NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath ==
        "Coherence Interference and Diffraction/Interference Example 4- Diffraction Limited Imaging.ZMX").FilePath;

    internal static NonSequentialDocument PlaneWaves(bool commonGroup = true, double tilt = 0, int nx = 65, int ny = 17)
    {
        const double sine = .05, hit = .004;
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            LocalCoordinateSystem = new(new(2, -3, 5), RotationYDegrees: tilt),
            Parameters = new DetectorRectangleParameters(.02, .01, nx, ny)
            { PsfWavelengthNumber = 1 }
        };
        var doc = new NonSequentialDocument("PSF plane wave control", [new("green", 550, 1, true)], [detector],
            traceSettings: new(UsePolarization: false, CoherentDetection: false) { UseUnpolarizedFresnel = false });
        foreach (var sign in new[] { -1, 1 })
        {
            var localDirection = new Vector3D(sign * sine, 0, Math.Sqrt(1 - sine * sine));
            var origin = new Vector3D(sign * hit, 0, 0) - localDirection * 10;
            var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            {
                LocalCoordinateSystem = new(doc.ToWorldPoint(detector.Id, origin)),
                Parameters = new SourceRayParameters(LocalDirection: doc.ToWorldDirection(detector.Id, localDirection))
                { Physics = new(new(false, 0, 0), commonGroup ? "laser" : sign.ToString()) }
            };
            doc.Insert(0, source);
        }
        return doc;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(23)]
    public void AllPixelWaveletsReproduceAnalyticalFringesInTheDetectorLocalFrame(double tilt)
    {
        var doc = PlaneWaves(tilt: tilt); var materials = Optic.CreateBlank().Materials;
        var trace = new NonSequentialDocumentTracer().Trace(doc, materials);
        var frame = Assert.Single(trace.Detectors); var coherent = frame.CoherentByWavelength![1];
        Assert.Equal(2, frame.PowerByWavelength[1].Count(p => p > 0));
        Assert.Empty(coherent.Modes); Assert.Single(coherent.ScalarModes);
        Assert.All(trace.Branches.SelectMany(b => b.Segments), s => { Assert.Null(s.IncidentField); Assert.NotNull(s.GeometricPhase); });
        var n = materials.Resolve("Air").RefractiveIndex(550);
        var expected = Enumerable.Range(0, 65).Select(x => 2 + 2 * Math.Cos(4 * Math.PI * n * .05 * ((x + .5) / 65 - .5) * .02 / .00055)).ToArray();
        var sum = expected.Sum() * 17;
        for (var y = 0; y < 17; y++) for (var x = 0; x < 65; x++)
            Assert.InRange(Math.Abs(coherent.PowerWatts[y * 65 + x] - expected[x] / sum * 2), 0, 3e-11);
        Assert.Equal(2, coherent.PowerWatts.Sum(), 11);
        Assert.Equal(2, trace.EnergyBalance.AccountedPowerWatts, 11);
        Assert.All(coherent.PowerWatts, p => Assert.True(p > 0));
    }

    [Fact]
    public void IndependentSourcesDoNotInterfereAndPsfNormalizationDoesNotDependOnTheOrdinaryPixelCheckbox()
    {
        var doc = PlaneWaves(false); var tracer = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
        foreach (var normalize in new[] { false, true })
        {
            var detector = doc.Objects.Single(o => o.Parameters is DetectorRectangleParameters);
            doc.Replace(detector.Id, detector with { Parameters = ((DetectorRectangleParameters)detector.Parameters) with { NormalizeCoherentPower = normalize } });
            var frame = tracer.Trace(doc, materials).Detectors.Single(); var psf = frame.CoherentByWavelength![1];
            Assert.Equal(2, psf.ScalarModes.Count); Assert.True(psf.NormalizeTotalPower);
            Assert.All(psf.PowerWatts, p => Assert.Equal(2d / (65 * 17), p, 12));
        }
    }

    [Fact]
    public void PixelCentreScalarPhaseUsesOpticalPathAndDoesNotPretendToBeAJonesComponent()
    {
        var doc = PlaneWaves(); doc.Remove(doc.Objects[0].Id);
        var materials = Optic.CreateBlank().Materials; var frame = new NonSequentialDocumentTracer().Trace(doc, materials).Detectors.Single();
        var phase = NonSequentialFieldViewBuilder.Extract(frame, 1, "laser", 0, NonSequentialFieldComponent.Scalar, NonSequentialFieldViewKind.PhaseDegrees);
        Assert.All(phase.Valid, Assert.True); Assert.Contains("Scalar", phase.Protocol);
        Assert.Throws<ArgumentException>(() => NonSequentialFieldViewBuilder.Extract(frame, 1, "laser", 0, NonSequentialFieldComponent.X, NonSequentialFieldViewKind.Real));
        Assert.Throws<ArgumentException>(() => NonSequentialFieldViewBuilder.Extract(frame, 1, "laser", 1, NonSequentialFieldComponent.Scalar, NonSequentialFieldViewKind.Real));
        var n = materials.Resolve("Air").RefractiveIndex(550);
        for (var x = 0; x < 65; x++)
        {
            var px = ((x + .5) / 65 - .5) * .02;
            // The remaining source is the -X wave, landing at -0.004 mm after 10 mm propagation.
            var expected = Complex.FromPolarCoordinates(1, 2 * Math.PI * Math.IEEERemainder(n * (10 - .05 * (px + .004)), .00055) / .00055);
            var actual = Complex.FromPolarCoordinates(1, phase.Values[x] * Math.PI / 180);
            Assert.InRange((actual - expected).Magnitude, 0, 3e-8);
        }
    }

    [Fact]
    public void CancelledFieldsAreNotAmplifiedFromRoundoffToFullPower()
    {
        var doc = PlaneWaves();
        foreach (var obj in doc.Objects.Where(o => o.Parameters is SourceRayParameters).ToArray())
        {
            var p = (SourceRayParameters)obj.Parameters;
            doc.Replace(obj.Id, obj with
            {
                LocalCoordinateSystem = new(new(2, -3, -5)),
                Parameters = p with
                { LocalDirection = new(0, 0, 1), Physics = p.Physics! with { PhaseDegrees = obj == doc.Objects[0] ? 0 : 180 } }
            });
        }
        var psf = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials).Detectors.Single().CoherentByWavelength![1];
        Assert.All(psf.PowerWatts, p => Assert.Equal(0, p));
        var frame = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials).Detectors.Single();
        var phase = NonSequentialFieldViewBuilder.Extract(frame, 1, "laser", 0, NonSequentialFieldComponent.Scalar, NonSequentialFieldViewKind.PhaseDegrees);
        Assert.All(phase.Valid, v => Assert.False(v));
    }

    [Theory]
    [InlineData("wavelength")]
    [InlineData("polarization")]
    [InlineData("index")]
    public void UnimplementedPsfCombinationsAreRejectedExplicitly(string kind)
    {
        var doc = PlaneWaves(); var detector = doc.Objects.Single(o => o.Parameters is DetectorRectangleParameters);
        if (kind == "wavelength")
        {
            doc.ReplaceWavelengths([new("g", 550, 1, true), new("r", 650, 1, false)]);
            var source = doc.Objects[0];
            Assert.Throws<NotSupportedException>(() => doc.Replace(source.Id, source with
            { Parameters = ((SourceRayParameters)source.Parameters) with { WavelengthNumber = 0 } }));
        }
        else
        {
            var p = (DetectorRectangleParameters)detector.Parameters;
            if (kind == "polarization") Assert.Throws<NotSupportedException>(() => doc.Replace(detector.Id, detector with { Parameters = p with { PolarizationComponent = 1 } }));
            else Assert.Throws<InvalidDataException>(() => doc.Replace(detector.Id, detector with { Parameters = p with { PsfWavelengthNumber = 2 } }));
        }
    }

    [Fact]
    public void ScalarPhaseSamplingSurvivesDatabaseReplayWithoutEnablingJonesTransport()
    {
        var doc = PlaneWaves(); var source = doc.Objects[0]; var p = (SourceRayParameters)source.Parameters;
        doc.Replace(source.Id, source with { Parameters = p with { AnalysisRayCount = 32, Physics = p.Physics! with { CoherenceLengthMillimeters = 160 } } });
        var header = NonSequentialRayDatabaseHeader.Create(doc); Assert.Equal(4, header.FormatVersion); Assert.True(header.HasGeometricPhase);
        using var stream = new MemoryStream(); NonSequentialDocumentTraceResult result;
        using (var writer = new NonSequentialRayDatabaseWriter(stream, header, true))
        { result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, sink: writer); writer.Complete(); }
        stream.Position = 0; using var reader = new NonSequentialRayDatabaseReader(stream, true);
        var branches = reader.ReadBranches().ToArray(); Assert.Equal(33, branches.Length);
        Assert.All(branches.SelectMany(b => b.Segments), s => { Assert.Null(s.IncidentField); Assert.NotNull(s.GeometricPhase); });
        var waves = branches.Where(b => b.SourceObjectId == source.Id).Select(b => b.Segments[0].GeometricPhase!.WavelengthNanometers).Distinct().ToArray();
        Assert.True(waves.Length > 20); Assert.All(waves, w => Assert.InRange(w, 549.999, 550.001));
        var replay = NonSequentialDetectorReconstruction.Reconstruct(doc, branches).Single();
        Assert.Equal(result.Detectors.Single().CoherentByWavelength![1].PowerWatts, replay.CoherentByWavelength![1].PowerWatts);
        using var wrong = new MemoryStream();
        Assert.Throws<ArgumentOutOfRangeException>(() => new NonSequentialRayDatabaseWriter(wrong, header with { FormatVersion = 3 }, true));
        using var old = new NonSequentialRayDatabaseWriter(wrong, header with { FormatVersion = 3, HasGeometricPhase = false }, true);
        Assert.Throws<InvalidDataException>(() => old.OnBranch(branches[0]));
    }

    [Fact]
    public void FresnelChildrenInheritOneScalarCarrierAndUseThePhysicalIndexForOpticalPath()
    {
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            LocalCoordinateSystem = new(new(0, 0, -10)),
            Parameters = new SourceRayParameters()
            { Physics = new(new(false, 0, 0), "split", 32) { CoherenceLengthMillimeters = 160 } }
        };
        var boundary = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, -2)), Parameters = new PlaneRectangleParameters(100, 100, NonSequentialSurfaceBehavior.Refractive, "Air", "BK7") };
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { Parameters = new DetectorRectangleParameters(.02, .02, 9, 9) { PsfWavelengthNumber = 1 } };
        var doc = new NonSequentialDocument("scalar split control", [new("green", 550, 1, true)], [source, boundary, detector],
            traceSettings: new(SplitFresnelRays: true) { UseUnpolarizedFresnel = true });
        var materials = Optic.CreateBlank().Materials; var trace = new NonSequentialDocumentTracer().Trace(doc, materials);
        Assert.Equal(3, trace.Branches.Count);
        var waves = trace.Branches.SelectMany(b => b.Segments).Select(s => s.GeometricPhase!.WavelengthNanometers).Distinct().ToArray();
        Assert.Single(waves);
        var arrival = trace.Branches.SelectMany(b => b.Segments).Single(s => s.ObjectId == detector.Id);
        var opl = 8 * materials.Resolve("Air").RefractiveIndex(550) + 2 * materials.Resolve("BK7").RefractiveIndex(550);
        var expected = Complex.FromPolarCoordinates(1, 32 * Math.PI / 180 + 2 * Math.PI * Math.IEEERemainder(opl, waves[0] * 1e-6) / (waves[0] * 1e-6));
        var actual = Complex.FromPolarCoordinates(1, arrival.GeometricPhase!.PhaseRadians);
        Assert.InRange((actual - expected).Magnitude, 0, 2e-8);
        Assert.All(trace.Branches.SelectMany(b => b.Segments), s => Assert.Null(s.IncidentField));
        Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 11);
    }

    [Theory]
    [InlineData("phase")]
    [InlineData("carrier")]
    [InlineData("medium")]
    [InlineData("group")]
    public void CorruptScalarMetadataCannotEnterAVersionFourDatabase(string kind)
    {
        var doc = PlaneWaves(); var branch = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials).Branches[0];
        var segment = branch.Segments[0]; var phase = segment.GeometricPhase!;
        var invalid = kind switch
        {
            "phase" => phase with { PhaseRadians = 4 },
            "carrier" => phase with { WavelengthNanometers = double.NaN },
            "medium" => phase with { RefractiveIndex = 0 },
            _ => phase with { CoherenceGroup = "\u0001" }
        };
        using var stream = new MemoryStream(); using var writer = new NonSequentialRayDatabaseWriter(stream, NonSequentialRayDatabaseHeader.Create(doc));
        Assert.Throws<InvalidDataException>(() => writer.OnBranch(branch with { Segments = [segment with { GeometricPhase = invalid }] }));
    }

    [Fact]
    public void CircularAngularPupilProducesTheAnalyticalAiryProfile()
    {
        const int half = 30;
        var pupil = (from y in Enumerable.Range(-half, 2 * half + 1)
                     from x in Enumerable.Range(-half, 2 * half + 1)
                     where x * x + y * y <= half * half
                     select (X: x * .05 / half, Y: y * .05 / half)).ToArray();
        var objects = pupil.Select(p =>
        {
            var k = new Vector3D(p.X, p.Y, Math.Sqrt(1 - p.X * p.X - p.Y * p.Y));
            return NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            {
                LocalCoordinateSystem = new(k * -10),
                Parameters = new SourceRayParameters(PowerWatts: 1d / pupil.Length, LocalDirection: k)
                { Physics = new(new(false, 0, 0), "pupil") }
            };
        }).ToList();
        objects.Add(NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { Parameters = new DetectorRectangleParameters(.04, .0001, 129, 1) { PsfWavelengthNumber = 1 } });
        var doc = new NonSequentialDocument("circular angular pupil", [new("green", 550, 1, true)], objects,
            traceSettings: new(UsePolarization: false) { UseUnpolarizedFresnel = false });
        var materials = Optic.CreateBlank().Materials;
        var psf = new NonSequentialDocumentTracer().Trace(doc, materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly))
            .Detectors.Single().CoherentByWavelength![1].RawPowerWatts;
        var n = materials.Resolve("Air").RefractiveIndex(550); var errors = new List<double>();
        for (var x = 0; x < 129; x++)
        {
            var q = 2 * Math.PI * n * .05 * ((x + .5) / 129 - .5) * .04 / .00055;
            double term = q / 2, sum = term;
            for (var j = 1; j < 60; j++) { term *= -q * q / (4 * j * (j + 1)); sum += term; }
            var expected = q == 0 ? 1 : Math.Pow(2 * sum / q, 2);
            errors.Add(Math.Abs(psf[x] / psf[64] - expected));
        }
        Assert.InRange(errors.Max(), 0, .006);
        output.WriteLine(JsonSerializer.Serialize(new { AirySources = pupil.Length, Pixels = 129, MaximumProfileError = errors.Max() }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PsfSwitchDoesNotEnableJonesFresnelLossesOrAlterGeometry(bool polarized)
    {
        var imported = ZemaxNonSequentialReader.Read(Example);
        var on = imported.Document!;
        Assert.True(on.TraceSettings.UsePolarization);
        if (!polarized) on.TraceSettings = on.TraceSettings with { UsePolarization = false };
        var off = on.Clone();
        var detector = off.Objects.Last(); off.Replace(detector.Id, detector with
        { Parameters = ((DetectorRectangleParameters)detector.Parameters) with { PsfWavelengthNumber = 0 } });
        var tracer = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
        var a = tracer.Trace(on, materials, new(RayCountOverride: 64)); var b = tracer.Trace(off, materials, new(RayCountOverride: 64));
        Assert.Equal(a.TotalBranchCount, b.TotalBranchCount);
        Assert.NotEmpty(a.Branches);
        Assert.Equal(a.Branches.Count, b.Branches.Count);
        foreach (var (x, y) in a.Branches.Zip(b.Branches))
        {
            Assert.Equal(x.Segments.Count, y.Segments.Count);
            foreach (var (p, q) in x.Segments.Zip(y.Segments))
            {
                Assert.Equal(p.End, q.End); Assert.Equal(p.OutgoingDirection, q.OutgoingDirection);
                Assert.InRange(Math.Abs(p.Intensity - q.Intensity), 0, 1e-9);
                Assert.Equal(polarized, p.IncidentField is not null);
                Assert.Equal(p.IncidentField, q.IncidentField);
            }
        }
        Assert.Equal(polarized, on.TraceSettings.UsePolarization);
        Assert.False(on.TraceSettings.CoherentDetection);
    }

    [Fact]
    public void PsfWorkAndCancellationUseBoundedSceneWideControls()
    {
        var budget = new NonSequentialPsfWork(); budget.Add(100_000_000);
        Assert.Throws<InvalidOperationException>(() => budget.Add(1));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        using var scope = ComputationCancellation.Push(cancellation.Token);
        Assert.Throws<OperationCanceledException>(() => new NonSequentialDocumentTracer().Trace(PlaneWaves(), Optic.CreateBlank().Materials));
    }

    [Fact]
    public void OrdinaryPolarizationStillAllowsStochasticPowerTracingWhenPsfIsOff()
    {
        var doc = PlaneWaves(); var detector = doc.Objects.Last(); doc.Replace(detector.Id, detector with
        { Parameters = ((DetectorRectangleParameters)detector.Parameters) with { PsfWavelengthNumber = 0 } });
        doc.ReplaceObjects(doc.Objects.Where(o => o.Parameters is SourceRayParameters).Select(o => o with
        { Parameters = ((SourceRayParameters)o.Parameters) with { Physics = new(new(false, 1, 0), "laser") } }).ToArray());
        doc.TraceSettings = doc.TraceSettings with { UsePolarization = true };
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(SplittingMode: NonSequentialSplittingMode.SimpleStochastic));
        Assert.All(trace.Branches.SelectMany(b => b.Segments), s => { Assert.NotNull(s.IncidentField); Assert.Null(s.GeometricPhase); });
    }

    [Fact]
    public void UnknownScatteringPhaseIsBlockedAndDisabledScatteringDataIsRetained()
    {
        var doc = PlaneWaves(); var model = new NonSequentialGaussianScattering([new(1, 1, .1, .1)]);
        doc.Insert(0, NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        { Parameters = new PlaneRectangleParameters(100, 100, NonSequentialSurfaceBehavior.Reflective) { GaussianScattering = model } });
        Assert.Throws<NotSupportedException>(() => new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials));
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = false };
        new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        Assert.Same(model, doc.Objects[0].Parameters.GaussianScattering);
    }

    [Fact]
    public void OriginalSavedRayCountProducesGeometricDataAndAnAllPixelPsf()
    {
        var imported = ZemaxNonSequentialReader.Read(Example); Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var doc = imported.Document!;
        Assert.Equal("1", imported.Records.Single(r => r.Keyword == "NSCD").Values[9]);
        Assert.True(doc.TraceSettings.UsePolarization);
        Assert.False(doc.TraceSettings.CoherentDetection);
        Assert.Equal(1000, NonSequentialDocumentTracer.SourceRayCount(doc));
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        Assert.Equal(2, trace.Detectors.Count);
        var psf = trace.Detectors[1].CoherentByWavelength!.Values.Single();
        Assert.Equal(9801, psf.PowerWatts.Count); Assert.Contains(psf.PowerWatts, p => p > 0);
        Assert.Equal(trace.Detectors[1].TotalPowerWatts, psf.PowerWatts.Sum(), 10);
        Assert.InRange(Math.Abs(trace.EnergyBalance.AccountedPowerWatts - trace.EnergyBalance.SourcePowerWatts), 0, 1e-10);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            Rays = 1000,
            trace.TotalBranchCount,
            trace.TotalSegmentCount,
            trace.EnergyBalance,
            Detectors = trace.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts }),
            PsfTotal = psf.PowerWatts.Sum(),
            PsfPeak = psf.PowerWatts.Max()
        }));
    }

    [Fact]
    public async Task ScalarPsfWithoutImportedPhaseConventionRequiresVersion45()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("plane-waves.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: PlaneWaves()), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 45);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(1, Assert.IsType<DetectorRectangleParameters>(saved.Objects.Last().Parameters).PsfWavelengthNumber);
        Assert.DoesNotContain(saved.Objects, o => o.Parameters is SourceParameters { Physics.PositiveTimePhaseConvention: true });
    }

    [Fact]
    public async Task NativeWorkspaceSavesReopensAndViewsScalarPsfPowerAndPhase()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential); await app.Documents.OpenAsync(Example);
        var detector = app.NonSequential.GetDocument().Objects.Last(); Assert.Equal(1, ((Dto.DetectorRectangleParameters)detector.Parameters).PsfWavelengthNumber);
        var path = files.Path("psf.staropt"); await app.Documents.SaveAsync(path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Contains(saved.Objects, o => o.Parameters is SourceParameters { Physics.PositiveTimePhaseConvention: true });
        await app.Documents.OpenAsync(path);
        var trace = await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase, RayDatabasePath: files.Path("psf.starrdb")));
        Assert.True(trace.DetectorPowerWatts > 0);
        var power = app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, DataType: Dto.NonSequentialDetectorDataType.CoherentPower));
        Assert.Contains(power.Values, v => v > 0);
        var phase = app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, DataType: Dto.NonSequentialDetectorDataType.FieldPhase,
            WavelengthNumber: 1, FieldComponent: NonSequentialFieldComponent.Scalar));
        Assert.Contains(phase.ValidPixels!, v => v);
    }

    [Fact]
    public async Task DuplicateEditorWavelengthNumbersSelectTheSamePhysicalPsfBin()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles(); using var app = WorkbenchApplication.Create();
        var doc = PlaneWaves(); doc.ReplaceWavelengths([new("green", 550, 1, true), new("alias", 550, 1, false)]);
        var original = doc.Objects.Last(); doc.Replace(original.Id, original with
        { Parameters = ((DetectorRectangleParameters)original.Parameters) with { PsfWavelengthNumber = 2 } });
        var path = files.Path("alias.staropt"); await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        await app.Documents.OpenAsync(path);
        var detector = app.NonSequential.GetDocument().Objects.Last();
        await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase, RayDatabasePath: files.Path("duplicate.starrdb"), RayCountOverride: 64));
        var first = app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, DataType: Dto.NonSequentialDetectorDataType.CoherentPower, WavelengthNumber: 1));
        var duplicate = app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, DataType: Dto.NonSequentialDetectorDataType.CoherentPower, WavelengthNumber: 2));
        Assert.Equal(first.Values, duplicate.Values); Assert.Contains(duplicate.Values, v => v > 0);
        var phase = app.NonSequentialAnalysis.GetDetectorView(new(detector.Id, DataType: Dto.NonSequentialDetectorDataType.FieldPhase, WavelengthNumber: 2, FieldComponent: NonSequentialFieldComponent.Scalar));
        Assert.Equal(2, phase.FieldSelection!.WavelengthNumber); Assert.Contains(phase.ValidPixels!, v => v);
    }
}
