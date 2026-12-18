using System.Numerics;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialPowerClosureTests
{
    private static void CheckPower(double expected, double actual) =>
        Assert.InRange(Math.Abs(expected - actual), 0, 1e-13);

    private static NonSequentialObjectDefinition Source(Vector3D direction, Vector3D origin, double watts) =>
        NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            LocalCoordinateSystem = new(origin),
            Parameters = new SourceRayParameters(LocalDirection: direction, PowerWatts: watts)
            {
                Physics = new(new SystemPolarization(false, .6, .8, 0, 45)) { PositiveTimePhaseConvention = true }
            }
        };

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public void PolarCapReplayBinsTheIncidentDirectionAndPreservesTheOutgoingRay(
        bool reflective, bool absorb, bool polarized)
    {
        foreach (var upstream in new[] { false, true })
        {
            var k = new Vector3D(.4, .1, 1);
            k /= k.Length;
            var cap = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            {
                LocalCoordinateSystem = new(new(2, -1, 3), RotationYDegrees: 17),
                Parameters = new DetectorRectangleParameters(20, 20, 61, 72, FrontOnly: false, Absorb: absorb)
                { Polar = new(60, 10, reflective) }
            };
            var doc = new NonSequentialDocument("cap", [new("green", 550, 1, true)], [cap],
                traceSettings: new() { UsePolarization = polarized });
            doc.Insert(0, Source(doc.ToWorldDirection(cap.Id, k), cap.LocalCoordinateSystem.Origin, 2.5));
            if (upstream)
                doc.Insert(1, NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
                {
                    LocalCoordinateSystem = cap.LocalCoordinateSystem with { Origin = doc.ToWorldPoint(cap.Id, new(0, 0, 3)) },
                    Parameters = new DetectorRectangleParameters(20, 20, 8, 8, Absorb: false)
                });
            using var stream = new MemoryStream();
            NonSequentialDocumentTraceResult result;
            using (var writer = new NonSequentialRayDatabaseWriter(stream, NonSequentialRayDatabaseHeader.Create(doc), true))
            {
                result = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, sink: writer);
                writer.Complete();
            }
            stream.Position = 0;
            using var reader = new NonSequentialRayDatabaseReader(stream, true);
            var branches = reader.ReadBranches().ToArray();
            var segment = Assert.Single(branches).Segments.Single(s => s.ObjectId == cap.Id);
            Assert.Equal(reflective, doc.ToLocalDirection(cap.Id, segment.OutgoingDirection).Z < 0);
            var direct = result.Detectors.Single(d => d.DetectorId == cap.Id);
            // theta = 22.4 deg, phi = 14.0 deg, one degree radial and five degrees azimuthal per bin.
            CheckPower(2.5, direct.PowerByWavelength[1][3 * 61 + 22]);
            foreach (var rays in new[] { result.Branches, branches })
            {
                var replay = Assert.Single(NonSequentialDetectorReconstruction.Reconstruct(doc, rays, detectorId: cap.Id));
                CheckPower(2.5, replay.TotalPowerWatts);
                Assert.Equal(direct.PowerByWavelength[1], replay.PowerByWavelength[1]);
                Assert.Equal(direct.HitCountByWavelength![1], replay.HitCountByWavelength![1]);
            }
        }
    }

    [Fact]
    public void InterpolatedDetectorReplaysTheLocalHitEvenWhenWorldCoordinatesLoseSubpixels()
    {
        var center = new Vector3D(1e10, -1e10, 0);
        var source = Source(new(.012345678901, .023456789012, 1), center - new Vector3D(0, 0, 10), 1);
        var panel = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            LocalCoordinateSystem = new(center),
            Parameters = new DetectorRectangleParameters(4, 4, 30, 30) { UsePixelInterpolation = true }
        };
        var doc = new NonSequentialDocument("subpixel", [new("primary", 550, 1, true)], [source, panel]);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
        var branch = Assert.Single(trace.Branches);
        var segment = Assert.Single(branch.Segments);
        var exact = Assert.Single(trace.Detectors).PowerByWavelength[1];
        Assert.Equal(4, exact.Count(p => p > 0));
        IReadOnlyList<double> Replay(NonSequentialRaySegment hit) =>
            Assert.Single(NonSequentialDetectorReconstruction.Reconstruct(doc, [branch with { Segments = [hit] }])).PowerByWavelength[1];
        Assert.Equal(exact, Replay(segment));
        var legacy = Replay(segment with { DetectorHit = null });
        Assert.NotEqual(exact, legacy);
        CheckPower(1, legacy.Sum());
        Assert.Equal(legacy, Replay(segment with { DetectorHit = new(0, 0, 0) }));
    }

    // Gram-Schmidt projection of the source X axis followed by k cross X. No Core
    // polarization transport, detector values or propagated fields enter this calculation.
    private static (Complex X, Complex Y, Complex Z) Launch(Vector3D k)
    {
        var d = Math.Sqrt(k.Y * k.Y + k.Z * k.Z);
        var y = Complex.FromPolarCoordinates(.8, -Math.PI / 4);
        return (.6 * d, (y * k.Z - .6 * k.X * k.Y) / d, (-y * k.Y - .6 * k.X * k.Z) / d);
    }

    private static double Power(Complex e) => e.Real * e.Real + e.Imaginary * e.Imaginary;

    [Theory]
    [InlineData(1)]
    [InlineData(2.5)]
    public void AbsoluteComponentPowerAndStokesCloseAtEachLosslessDistance(double watts)
    {
        var k = new Vector3D(.12, .06, 1);
        k /= k.Length;
        var e = Launch(k);
        double[] expected = [1, Power(e.X), Power(e.Y), Power(e.Z), Power(e.X) + Power(e.Y)];
        var materials = Optic.CreateBlank().Materials;
        for (var step = 0; step < 16; step++)
        {
            var source = Source(k, new Vector3D(1.2, .8, 0) - k * (10 - .00055 * step / 16), watts);
            for (var flag = 0; flag < expected.Length; flag++)
            {
                var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
                { Parameters = new DetectorRectangleParameters(8, 6, 8, 6) { PolarizationComponent = flag } };
                var doc = new NonSequentialDocument("projection", [new("green", 550, 1, true)], [source, detector],
                    traceSettings: new() { UsePolarization = true, CoherentDetection = false });
                var trace = new NonSequentialDocumentTracer().Trace(doc, materials);
                var segment = Assert.Single(Assert.Single(trace.Branches).Segments);
                CheckPower(1, segment.IncidentField!.State.Power);
                CheckPower(watts, segment.IncidentField.PowerWatts);
                CheckPower(watts, segment.Intensity);
                var frame = Assert.Single(trace.Detectors);
                var stokes = frame.StokesByWavelength![1];
                CheckPower(watts * expected[flag], frame.TotalPowerWatts);
                CheckPower(watts * expected[flag], frame.PowerByWavelength[1][29]);
                CheckPower(watts * expected[flag], stokes.I[29] + stokes.LongitudinalPowerWatts[29]);
            }
        }
    }

    [Fact]
    public void LedSegmentWattsFollowIndependentMeridionalFresnelPowersAtEveryPhase()
    {
        using var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(NonSequentialPolarDetectorTests.Evidence,
            "native-led-paired/native-led-paired.json")));
        var materials = Optic.CreateBlank().Materials;
        foreach (var row in data.RootElement.EnumerateArray())
        {
            var doc = NonSequentialPolarDetectorTests.PairedLedDocument(row);
            var source = doc.Objects.Single(o => o.Parameters is SourceRayParameters);
            var k = ((SourceRayParameters)source.Parameters).Direction;
            var phi = row.GetProperty("phi").GetDouble() * Math.PI / 180;
            var launch = Launch(k);
            // All interactions are in the same meridional plane, so s and p powers
            // can be followed independently, with no common optical phase term.
            var s = Power(-Math.Sin(phi) * launch.X + Math.Cos(phi) * launch.Y);
            var p = 1 - s;
            var native = row.GetProperty("rays")[0].GetProperty("segments").EnumerateArray().Skip(1).ToArray();
            var expected = new List<double> { 1 };
            foreach (var face in native.SkipLast(1))
            {
                double N(string key) => face.GetProperty(key).GetDouble();
                var ci = Math.Abs(N("l") * N("xNorm") + N("m") * N("yNorm") + N("n") * N("zNorm"));
                var mirror = face.GetProperty("status").GetString() == "Reflected";
                var n1 = N("index");
                var n2 = mirror ? new Complex(.7, 7) : Complex.One;
                var ct = Complex.Sqrt(1 - (n1 / n2) * (n1 / n2) * (1 - ci * ci));
                var rs = Power((n1 * ci - n2 * ct) / (n1 * ci + n2 * ct));
                var rp = Power((n2 * ci - n1 * ct) / (n2 * ci + n1 * ct));
                s *= mirror ? rs : 1 - rs;
                p *= mirror ? rp : 1 - rp;
                expected.Add(s + p);
            }
            for (var step = 0; step < 16; step++)
            {
                var distance = .00046 / native[0].GetProperty("index").GetDouble() * step / 16;
                doc.Replace(source.Id, source with
                {
                    LocalCoordinateSystem = source.LocalCoordinateSystem with
                    { Origin = source.LocalCoordinateSystem.Origin + k * distance }
                });
                var trace = new NonSequentialDocumentTracer().Trace(doc, materials);
                var segments = Assert.Single(trace.Branches).Segments;
                Assert.Equal(expected.Count, segments.Count);
                for (var i = 0; i < segments.Count; i++)
                {
                    var field = segments[i].IncidentField!;
                    CheckPower(1, field.State.Power);
                    CheckPower(expected[i], field.PowerWatts);
                    CheckPower(expected[i], segments[i].Intensity);
                }
                CheckPower(expected[^1], Assert.Single(trace.Detectors).TotalPowerWatts);
            }
        }
    }
}
