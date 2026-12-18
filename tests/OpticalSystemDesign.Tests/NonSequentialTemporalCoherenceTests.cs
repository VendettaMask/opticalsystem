using System.Numerics;
using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialTemporalCoherenceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static string Example => NonSequentialExampleCatalog.Examples.Single(e => e.RelativePath ==
        "Coherence Interference and Diffraction/Interference Example 3- Coherence Length Reduces Fringe Visibility.ZMX").FilePath;

    private static NonSequentialDocument Scene(double length, double distance = 10, int rays = 4096) => new("coherence control",
        [new("green", 550, 1, true)],
        [NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        { Parameters = new SourceRayParameters(AnalysisRayCount: rays)
            { Physics = new(new(false, 1, 0), "laser") { CoherenceLengthMillimeters = length } } },
        NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        { LocalCoordinateSystem = new(new(0, 0, distance)), Parameters = new DetectorRectangleParameters(4, 4, 1, 1) }],
        traceSettings: new(CoherentDetection: true));

    [Theory]
    [InlineData(.01)]
    [InlineData(120)]
    [InlineData(160)]
    public void UniformPhaseBandwidthFollowsTheAnalyticalNarrowBandCoherenceEnvelope(double distance)
    {
        const int count = 32768; const double length = 160;
        var doc = Scene(length, distance, count);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var mode = trace.Detectors.Single().CoherentByWavelength![1].Modes.Single();
        var mean = mode.First[0].Field.X.Magnitude / Math.Sqrt(count);
        var x = Math.PI * distance / length;
        // Uniform wavelength approaches sinc in the narrow-band limit; lambda/Lc < 4e-6 here.
        var envelope = Math.Abs(Math.Sin(x) / x);
        Assert.InRange(Math.Abs(mean - envelope), 0, .025);
        Assert.Equal(1, trace.EnergyBalance.SourcePowerWatts, 12);
        Assert.Equal(1, trace.Detectors.Single().TotalPowerWatts, 12);
        Assert.All(trace.Branches.SelectMany(b => b.Segments), s => Assert.Equal(550, s.WavelengthNanometers));
        output.WriteLine(JsonSerializer.Serialize(new { distance, length, count, mean, envelope }));
    }

    [Fact]
    public void PhaseRealizationsAreUniformAndSurviveInterfacesWithoutChangingNominalGeometry()
    {
        var doc = Scene(160);
        var source = doc.Objects[0];
        doc.Replace(source.Id, source with
        {
            LocalCoordinateSystem = new(new(0, 0, -2)),
            Parameters = ((SourceRayParameters)source.Parameters) with { LocalDirection = new(.2, 0, 1) }
        });
        var boundary = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.PlaneRectangle) with
        { Parameters = new PlaneRectangleParameters(100, 100, NonSequentialSurfaceBehavior.Refractive, "Air", "BK7") };
        doc.Insert(1, boundary);
        var tracer = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
        var finite = tracer.Trace(doc, materials, new(MaximumRetainedBranches: 20000));
        var old = doc.Clone();
        old.Replace(source.Id, old.Objects[0] with
        {
            Parameters = ((SourceRayParameters)old.Objects[0].Parameters) with
            { Physics = ((SourceRayParameters)old.Objects[0].Parameters).Physics! with { CoherenceLengthMillimeters = 0 } }
        });
        var monochromatic = tracer.Trace(old, materials, new(MaximumRetainedBranches: 20000));
        Assert.Equal(monochromatic.TotalBranchCount, finite.TotalBranchCount);
        foreach (var (a, b) in monochromatic.Branches.Zip(finite.Branches))
            foreach (var (x, y) in a.Segments.Zip(b.Segments))
            {
                Assert.Equal(x.Start, y.Start); Assert.Equal(x.End, y.End); Assert.Equal(x.OutgoingDirection, y.OutgoingDirection);
                Assert.Equal(x.WavelengthNanometers, y.WavelengthNanometers);
                Assert.InRange(Math.Abs(x.Intensity - y.Intensity), 0, 1e-12);
            }
        var first = finite.Branches.Where(b => b.Level == 0).Select(b => b.Segments.First().IncidentField!.State.PhaseWavelengthNanometers!.Value).ToArray();
        Assert.Equal(4096, first.Length);
        var width = 550 * 550 * 1e-6 / 160;
        var normalized = first.Select(w => (w - 550) / width).ToArray();
        Assert.All(normalized, v => Assert.InRange(v, -.500001, .500001));
        Assert.InRange(normalized.Average(), -.025, .025);
        Assert.InRange(normalized.Average(v => v * v), .075, .091);
        Assert.All(finite.Branches, branch => Assert.Single(branch.Segments.Select(s => s.IncidentField!.State.PhaseWavelengthNanometers).Distinct()));
    }

    [Fact]
    public void FiniteCoherenceDoesNotConsumeGeometricSpectralOrSobolEmissionSamples()
    {
        foreach (var sobol in new[] { false, true })
        {
            var doc = Scene(160, rays: 1024); var original = doc.Objects[0];
            doc.ReplaceWavelengths([new("green", 550, 1, true), new("red", 650, 2, false)]);
            var p = new SourceRectangleParameters(1, 2, 3, WavelengthNumber: 0, AnalysisRayCount: 1024)
            { Physics = ((SourceRayParameters)original.Parameters).Physics! with { UseSobolSampling = sobol } };
            doc.Replace(original.Id, original with { Kind = NonSequentialObjectKind.SourceRectangle, Parameters = p });
            var old = doc.Clone();
            old.Replace(original.Id, old.Objects[0] with
            {
                Parameters = p with
                { Physics = p.Physics! with { CoherenceLengthMillimeters = 0 } }
            });
            var tracer = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
            var finite = tracer.Trace(doc, materials); var central = tracer.Trace(old, materials);
            Assert.Equal(1024, finite.Branches.Count);
            foreach (var (a, b) in finite.Branches.Zip(central.Branches))
            {
                var x = Assert.Single(a.Segments); var y = Assert.Single(b.Segments);
                Assert.Equal(x.Start, y.Start); Assert.Equal(x.End, y.End); Assert.Equal(x.OutgoingDirection, y.OutgoingDirection);
                Assert.Equal(x.WavelengthNanometers, y.WavelengthNanometers); Assert.Equal(x.Intensity, y.Intensity);
            }
        }
    }

    [Fact]
    public void PixelCentreCorrectionUsesTheStoredPhaseWavelength()
    {
        var doc = Scene(.001, 1, 1); var source = doc.Objects[0];
        var origin = new Vector3D(.123, 0, 0); var k = new Vector3D(.3, 0, 1); k /= k.Length;
        doc.Replace(source.Id, source with
        {
            LocalCoordinateSystem = new(origin),
            Parameters = ((SourceRayParameters)source.Parameters) with { LocalDirection = k }
        });
        var materials = Optic.CreateBlank().Materials;
        var trace = new NonSequentialDocumentTracer().Trace(doc, materials);
        var phaseWave = trace.Branches.Single().Segments.Single().IncidentField!.State.PhaseWavelengthNanometers!.Value * 1e-6;
        var opticalDistance = materials.Resolve("Air").RefractiveIndex(550) * (k.X * -origin.X + k.Z);
        var phase = 2 * Math.PI * Math.IEEERemainder(opticalDistance, phaseWave) / phaseWave;
        var expected = Complex.FromPolarCoordinates(k.Z, phase);
        var actual = trace.Detectors.Single().CoherentByWavelength![1].Modes.Single().First[0].Field.X;
        Assert.InRange((actual - expected).Magnitude, 0, 1e-8);
    }

    [Fact]
    public void SelectingOneSourceRetainsItsPhaseRealizationFromTheWholeSceneTrace()
    {
        var doc = Scene(160); var first = doc.Objects[0];
        var second = first with { Id = Guid.NewGuid(), Name = "second source" }; doc.Insert(1, second);
        var tracer = new NonSequentialDocumentTracer(); var materials = Optic.CreateBlank().Materials;
        var all = tracer.Trace(doc, materials, new(MaximumRetainedBranches: 8192));
        var selected = tracer.Trace(doc, materials, new(SourceObjectId: second.Id, MaximumRetainedBranches: 4096));
        Assert.Equal(all.Branches.Where(b => b.SourceObjectId == second.Id)
            .Select(b => b.Segments[0].IncidentField!.State.PhaseWavelengthNanometers),
            selected.Branches.Select(b => b.Segments[0].IncidentField!.State.PhaseWavelengthNanometers));
    }

    [Fact]
    public void InvalidBandwidthIsRejectedAndZeroCoherenceKeepsTheLegacyDatabaseVersion()
    {
        foreach (var length in new[] { -1, double.NaN, double.PositiveInfinity, .0001, 550 * .5e-6 })
            Assert.Throws<InvalidDataException>(() => Scene(length));
        var old = Scene(0);
        Assert.Equal(2, NonSequentialRayDatabaseHeader.Create(old).FormatVersion);
        var trace = new NonSequentialDocumentTracer().Trace(old, Optic.CreateBlank().Materials);
        Assert.All(trace.Branches.SelectMany(b => b.Segments), s => Assert.Null(s.IncidentField!.State.PhaseWavelengthNanometers));
        Assert.Equal(1, trace.Detectors.Single().CoherentByWavelength![1].PowerWatts[0], 11);
    }

    [Fact]
    public void DatabaseV3PreservesPhaseWavelengthsAndReconstructsExactlyTheSameDetector()
    {
        var doc = Scene(160); var materials = Optic.CreateBlank().Materials;
        var header = NonSequentialRayDatabaseHeader.Create(doc); Assert.Equal(3, header.FormatVersion);
        using var stream = new MemoryStream();
        NonSequentialDocumentTraceResult trace;
        using (var writer = new NonSequentialRayDatabaseWriter(stream, header, true))
        { trace = new NonSequentialDocumentTracer().Trace(doc, materials, sink: writer); writer.Complete(); }
        stream.Position = 0;
        using var reader = new NonSequentialRayDatabaseReader(stream, true);
        var branches = reader.ReadBranches().ToArray();
        var replay = NonSequentialDetectorReconstruction.Reconstruct(doc, branches);
        Assert.Equal(JsonSerializer.Serialize(trace.Detectors), JsonSerializer.Serialize(replay));
        Assert.All(branches.SelectMany(b => b.Segments), s => Assert.True(s.IncidentField!.State.PhaseWavelengthNanometers > 0));
        using var oldStream = new MemoryStream();
        using var downgraded = new NonSequentialRayDatabaseWriter(oldStream, header with { FormatVersion = 2 }, true);
        Assert.Contains("version 3", Assert.Throws<InvalidDataException>(() => downgraded.OnBranch(branches[0])).Message);
        var incident = branches[0].Segments[0].IncidentField!;
        Assert.Throws<InvalidDataException>(() => NonSequentialFieldValidation.Validate(incident with
        { State = incident.State with { PhaseWavelengthNanometers = 0 } }));
    }

    [Theory]
    [InlineData("MM", 1)]
    [InlineData("CM", 10)]
    public void NativeCoherenceLengthsRespectUnitsAndImportedSourcesShareOneExplicitGroup(string unit, double scale)
    {
        var source = NonSequentialRaySourceCountTests.Text().Split("NSOH NSC_DETE")[0];
        source = source.Replace("UNIT MM", "UNIT " + unit);
        var second = source[source.IndexOf("NSOH", StringComparison.Ordinal)..];
        var length = (160 / scale).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var imported = ZemaxNonSequentialReader.Parse(source + $"\nNSCS 6 0 1 0 0 0 0 {length} 0 0 0 0\n" + second);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var emitters = imported.Document!.Objects.Select(o => (SourceParameters)o.Parameters).ToArray();
        Assert.Equal(160, emitters[0].Physics!.CoherenceLengthMillimeters);
        Assert.Equal(0, emitters[1].Physics!.CoherenceLengthMillimeters);
        Assert.NotNull(emitters[0].Physics!.CoherenceGroup);
        Assert.Equal(emitters[0].Physics!.CoherenceGroup, emitters[1].Physics!.CoherenceGroup);
    }

    [Fact]
    public void ImportedSourcesInterfereThroughTheirExplicitCommonGroup()
    {
        var source = NonSequentialRaySourceCountTests.Text(1).Split("NSOH NSC_DETE")[0];
        var second = source[source.IndexOf("NSOH", StringComparison.Ordinal)..];
        var detector = NonSequentialRaySourceCountTests.Text(1).Split("NSOH NSC_DETE")[1]
            .Replace("NSOD 3 4", "NSOD 3 1").Replace("NSOD 4 4", "NSOD 4 1");
        var imported = ZemaxNonSequentialReader.Parse(source + "\nNSCS 6 0 1 0 0 0 0 0 0 0 0 0\n"
            + second + "\nNSCS 6 0 1 0 0 0 180 0 0 0 0 0\nNSOH NSC_DETE" + detector);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        imported.Document!.TraceSettings = imported.Document.TraceSettings with { CoherentDetection = true };
        var frame = new NonSequentialDocumentTracer().Trace(imported.Document, Optic.CreateBlank().Materials).Detectors.Single();
        Assert.Equal(4, frame.TotalPowerWatts, 12);
        Assert.Single(frame.CoherentByWavelength![1].Modes);
        Assert.InRange(frame.CoherentByWavelength[1].PowerWatts[0], 0, 1e-20);
    }

    [Fact]
    public void PhysicalWavelengthGroupBudgetDoesNotCountRepeatedRowsOrUnusedSpectralMetadata()
    {
        var doc = Scene(160); var source = doc.Objects[0];
        doc.ReplaceWavelengths(Enumerable.Range(0, 24).Select(i => new NonSequentialWavelength("green " + i, 550, 1, i == 0)).ToArray());
        doc.Replace(source.Id, source with { Parameters = ((SourceRayParameters)source.Parameters) with { WavelengthNumber = 0 } });
        Assert.Equal(58, NonSequentialFieldBudget.NumericSlots(doc));
    }

    [Fact]
    public void ActivePhaseBandwidthIgnoresZeroWeightAndUnusedSpectralBands()
    {
        foreach (var explicitSpectrum in new[] { false, true })
            foreach (var monochromatic in new[] { false, true })
            {
                var doc = Scene(.0003); var source = doc.Objects[0];
                doc.ReplaceWavelengths([new("green", 550, 1, true), new("inactive infrared", 900, 0, false)]);
                var p = (SourceRayParameters)source.Parameters;
                doc.Replace(source.Id, source with
                {
                    Parameters = p with
                    {
                        WavelengthNumber = monochromatic ? 1 : 0,
                        Physics = p.Physics! with
                        {
                            Spectrum = !explicitSpectrum ? null : monochromatic
                        ? [new(900, 1)] : [new(550, 1), new(900, 0)]
                        }
                    }
                });
                Assert.Equal(76, NonSequentialFieldBudget.NumericSlots(doc));
                var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
                Assert.All(trace.Branches.SelectMany(b => b.Segments), s => Assert.Equal(550, s.WavelengthNanometers));
            }
    }

    [Fact]
    public async Task CoherenceLengthAloneRequiresVersion42AndSurvivesReopen()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("coherence-only.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: Scene(80)), path);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 42);
        var scene = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var source = Assert.IsType<SourceRayParameters>(scene.Objects[0].Parameters);
        Assert.Equal(80, source.Physics!.CoherenceLengthMillimeters);
        Assert.False(source.Physics.PositiveTimePhaseConvention);
    }

    [Fact]
    public async Task OriginalExampleOpensTracesEditsAndReopensWithTheCoherenceVersionGate()
    {
        var imported = ZemaxNonSequentialReader.Read(Example);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        Assert.Equal(160, ((SourceParameters)imported.Document!.Objects[1].Parameters).Physics!.CoherenceLengthMillimeters);
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create(); app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(Example);
        Assert.True((await app.NonSequentialAnalysis.PrepareLayoutSessionAsync()).BranchCount > 0);
        var source = app.NonSequential.GetDocument().Objects[1];
        var p = Assert.IsAssignableFrom<Dto.SourceParameters>(source.Parameters);
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(source) with
        { Parameters = p with { Physics = p.Physics! with { CoherenceLengthMillimeters = 80 } } });
        Assert.True(app.Documents.Undo()); Assert.True(app.Documents.Redo());
        var path = files.Path("coherence.staropt"); await app.Documents.SaveAsync(path);
        // The imported source also persists its positive-time phase convention.
        Assert.True(((SourceParameters)imported.Document.Objects[1].Parameters).Physics!.PositiveTimePhaseConvention);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.True(((SourceParameters)saved.Objects[1].Parameters).Physics!.PositiveTimePhaseConvention);
        await app.Documents.OpenAsync(path);
        Assert.Equal(80, ((Dto.SourceParameters)app.NonSequential.GetDocument().Objects[1].Parameters).Physics!.CoherenceLengthMillimeters);
        var current = app.NonSequential.GetDocument();
        app.NonSequential.UpdateSceneSettings(new(current.Name, current.AmbientMaterial, current.Wavelengths,
            current.TraceSettings with { CoherentDetection = true }), app.NonSequential.GetDesignSceneIdentity(), app.Events.Revision);
        var traced = await app.NonSequentialAnalysis.TraceAsync(new(Dto.NonSequentialTraceOutputMode.RayDatabase,
            RayDatabasePath: files.Path("coherence.starrdb"), RayCountOverride: 256));
        Assert.True(traced.DetectorPowerWatts > 0);
    }

    [Fact]
    public void OriginalSavedRayCountCompletesWithEveryDetectorAndConservedPower()
    {
        var imported = ZemaxNonSequentialReader.Read(Example);
        Assert.True(imported.CanApply, string.Join("\n", imported.Diagnostics));
        var doc = imported.Document!;
        var result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
            new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        Assert.Equal(100000, NonSequentialDocumentTracer.SourceRayCount(doc));
        Assert.Equal(3, result.Detectors.Count); Assert.All(result.Detectors, d => Assert.True(d.TotalPowerWatts > 0));
        Assert.InRange(Math.Abs(result.EnergyBalance.SourcePowerWatts - result.EnergyBalance.AccountedPowerWatts), 0, 1e-9);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            Mode = "original settings",
            result.TotalBranchCount,
            result.TotalSegmentCount,
            result.EnergyBalance,
            Detectors = result.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts })
        }));
        doc.TraceSettings = doc.TraceSettings with { CoherentDetection = true };
        var coherent = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
            new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
        Assert.All(coherent.Detectors, d => Assert.NotNull(d.CoherentByWavelength));
        output.WriteLine(JsonSerializer.Serialize(new
        {
            Mode = "coherent detection enabled",
            coherent.TotalBranchCount,
            coherent.TotalSegmentCount,
            coherent.EnergyBalance,
            Detectors = coherent.Detectors.Select(d => new
            {
                d.DetectorName,
                d.TotalPowerWatts,
                CoherentPower = d.CoherentByWavelength!.Values.Sum(w => w.PowerWatts.Sum())
            })
        }));
    }
}
