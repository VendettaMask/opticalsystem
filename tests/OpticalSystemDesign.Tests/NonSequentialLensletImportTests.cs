using System.Globalization;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialLensletImportTests(ITestOutputHelper output)
{
    internal static string OriginalPath => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Miscellaneous", "Digital_projector_flys_eye_homogenizer.zmx");
    private static NonSequentialDocument Scene(RectangularLensletArrayParameters p) => new("lenslets", [new("green", 550, 1, true)],
        [NonSequentialObjectDefinition.Create(NonSequentialObjectKind.RectangularLensletArray) with { Parameters = p }],
        traceSettings: new() { SplitFresnelRays = false, UseUnpolarizedFresnel = false });
    private static ZemaxNscImportResult Parse(string type, double[] values, string material = "", string unit = "MM") => ZemaxNonSequentialReader.Parse(
        $"MODE NSC\nUNIT {unit}\nWAVM 1 .55 1\nSURF 1\nNSOH {type} 0 0\nNSOP 0 0 0 0 0 0 {material}\n" +
        string.Join('\n', values.Select((v, i) => $"NSOD {i + 1} {v.ToString("R", CultureInfo.InvariantCulture)} 0")));

    [Theory]
    [InlineData("NSC_VSRR")]
    [InlineData("NSC_VSRE")]
    [InlineData("NSC_VSRC")]
    public void VolumeSourceImportPreservesHalfWidthsFullSolidAngleAndSavedCounts(string type)
    {
        const int count = 24_000; double[] values = [17, count, 3, 1, 0, 2, 3, 4];
        var import = Parse(type, values, unit: "IN"); Assert.True(import.CanApply, string.Join('\n', import.Diagnostics)); var doc = import.Document!;
        var source = Assert.IsAssignableFrom<SourceParameters>(doc.Objects.Single().Parameters);
        Assert.Equal(17, source.LayoutRayCount); Assert.Equal(count, NonSequentialDocumentTracer.SourceRayCount(doc));
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(MaximumRetainedBranches: count));
        Assert.Equal(count, trace.Branches.Count); Assert.Equal(3, trace.EnergyBalance.EscapedPowerWatts, 9);
        var points = trace.Branches.Select(b => b.FinalOrigin!.Value).ToArray(); var directions = trace.Branches.Select(b => b.FinalDirection!.Value).ToArray();
        foreach (var p in points)
        {
            var x = p.X / (2 * 25.4); var y = p.Y / (3 * 25.4); var z = p.Z / (4 * 25.4);
            Assert.InRange(Math.Abs(x), 0, 1); Assert.InRange(Math.Abs(y), 0, 1); Assert.InRange(Math.Abs(z), 0, 1);
            if (type == "NSC_VSRE") Assert.InRange(x * x + y * y + z * z, 0, 1 + 1e-12);
            if (type == "NSC_VSRC") Assert.InRange(x * x + y * y, 0, 1 + 1e-12);
        }
        var expected = type == "NSC_VSRR" ? 1d / 3 : type == "NSC_VSRC" ? .25 : .2;
        Assert.InRange(Math.Abs(points.Average(p => p.X * p.X / Math.Pow(2 * 25.4, 2)) - expected), 0, .012);
        Assert.InRange(Math.Abs(directions.Average(d => d.Z)), 0, .02);
        Assert.InRange(Math.Abs(directions.Average(d => d.Z * d.Z) - 1d / 3), 0, .012);
        values[0] = 17.5; Assert.False(Parse(type, values).CanApply); values[0] = 17;
        values[4] = 1; Assert.False(Parse(type, values).CanApply); values[4] = 0;
        Assert.False(Parse(type, values, "BK7").CanApply);
        Assert.False(Parse(type, values.Append(0).ToArray()).CanApply);
    }

    [Theory]
    [InlineData(20, 0, -30, -1)]
    [InlineData(-20, -1, 0, 0)]
    [InlineData(0, 0, 15, -2)]
    public void EveryRectangularCellHasExactConicCapsIncludingItsCorners(double rf, double kf, double rb, double kb)
    {
        var p = new RectangularLensletArrayParameters(2, 3, 6, rf, kf, rb, kb, 3, 2); var doc = Scene(p); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        double Sag(double r, double k, double x, double y) => r == 0 ? 0 : (x * x + y * y) / r / (1 + Math.Sqrt(1 - (1 + k) * (x * x + y * y) / (r * r)));
        foreach (var cx in new[] { -4d, 0, 4 }) foreach (var cy in new[] { -3d, 3 }) foreach (var x in new[] { -1.99, 0, 1.99 }) foreach (var y in new[] { -2.99, 0, 2.99 })
        {
            var front = scene.Intersect(new(new(cx + x, cy + y, -5), new(0, 0, 1), 550))!; Assert.NotNull(front); Assert.Equal(1, front.FaceNumber); Assert.True(front.Entering);
            var z = Sag(rf, kf, x, y); Assert.Equal(z, front.Position.Z, 10); var c = rf == 0 ? 0 : 1 / rf;
            Assert.Equal(-c * x / (1 - (1 + kf) * c * z), front.Normal.X / front.Normal.Z, 10);
            var back = scene.Intersect(new(front.Position + new Vector3D(0, 0, 1e-5), new(0, 0, 1), 550))!;
            Assert.Equal(2, back.FaceNumber); Assert.False(back.Entering); Assert.Equal(6 + Sag(rb, kb, x, y), back.Position.Z, 10);
        }
        Assert.Null(scene.Intersect(new(new(6.01, 0, -5), new(0, 0, 1), 550)));
        Assert.Null(scene.Intersect(new(new(0, 6.01, -5), new(0, 0, 1), 550)));
        Assert.All(NonSequentialDisplayGeometry.LocalFaces(doc, doc.Objects.Single()).SelectMany(f => f), v =>
            { Assert.InRange(v.X, -6, 6); Assert.InRange(v.Y, -6, 6); });
    }

    [Fact]
    public void ObliqueCellSelectionMatchesAnIndependentUnprunedConicSearch()
    {
        foreach (var radius in new[] { -20d, 20d })
        {
            var p = new RectangularLensletArrayParameters(2, 3, 6, radius, -1, 0, 0, 3, 2); var scene = NonSequentialDocumentTracer.CompileIntersections(Scene(p));
            foreach (var x in new[] { -8d, -3, 1, 5 }) foreach (var y in new[] { -7d, -2, 2, 7 }) foreach (var slope in new[] { -.6, .6 })
            {
                var origin = new Vector3D(x, y, -5); var direction = new Vector3D(slope, .2, 1); direction /= direction.Length;
                var expected = double.PositiveInfinity;
                foreach (var cx in new[] { -4d, 0, 4 }) foreach (var cy in new[] { -3d, 3 })
                {
                    var o = origin - new Vector3D(cx, cy, 0); var hit = new OpticalSystemDesign.Core.Geometries.StandardGeometry(radius, -1).DistanceToIntersection(o, direction);
                    if (!hit.IsHit || hit.Distance <= 1e-7) continue; var h = o + hit.Distance * direction;
                    if (Math.Abs(h.X) < 2 && Math.Abs(h.Y) < 3) expected = Math.Min(expected, hit.Distance);
                }
                var actual = scene.Intersect(new(origin, direction, 550));
                // Rays missing every front cap can legitimately enter an exterior side wall.
                if (double.IsFinite(expected) && actual?.FaceNumber == 1) Assert.Equal(expected, (actual.Position - origin).Length, 9);
                else if (double.IsFinite(expected)) Assert.True(actual is { FaceNumber: 3 } && (actual.Position - origin).Length < expected);
            }
        }
    }

    [Fact]
    public void ContiguousCellsHaveNoSpuriousInteriorWallsAndObliqueExitsUseTheActualMedium()
    {
        var p = new RectangularLensletArrayParameters(1, 1, 4, 0, 0, 0, 0, 5, 3, "BK7"); var doc = Scene(p);
        var ray = new RealRay(new(-3.5, 0, 2), new Vector3D(1, 0, .1) / Math.Sqrt(1.01), 550);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: ray));
        var segment = Assert.Single(Assert.Single(trace.Branches).Segments); Assert.Equal(5, segment.End.X, 10); Assert.Equal(3, segment.FaceNumber);
        Assert.Equal(8.5 * Math.Sqrt(1.01) * Optic.CreateBlank().Materials.Resolve("BK7").RefractiveIndex(550), segment.CumulativeOpticalPathLength, 9);
        var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        var outside = scene.Intersect(new(new(7, .5, 2), new(-1, 0, 0), 550))!; Assert.True(outside.Entering); Assert.Equal(3, outside.FaceNumber);
        Assert.Equal(1, outside.Normal.X, 12);
    }

    [Fact]
    public void LensletRefractionMatchesAnIndependentRotationalLensWithinASingleCell()
    {
        var materials = Optic.CreateBlank().Materials;
        foreach (var x in new[] { -.8, .4, 1.8 }) foreach (var y in new[] { -.6, 1.4 })
        {
            var p = new RectangularLensletArrayParameters(2, 2, 5, 20, -1, -30, 0, 1, 1, "BK7"); var a = Scene(p);
            var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with { Parameters = new StandardLensParameters(20, -30, -1, 0, 5, 3, "BK7") };
            var b = new NonSequentialDocument("independent", a.Wavelengths, [lens], traceSettings: a.TraceSettings);
            var ray = new RealRay(new(x, y, -2), new(0, 0, 1), 550);
            var left = new NonSequentialDocumentTracer().Trace(a, materials, new(DirectRay: ray)).Branches.Single().Segments;
            var right = new NonSequentialDocumentTracer().Trace(b, materials, new(DirectRay: ray)).Branches.Single().Segments;
            Assert.Equal(right.Count, left.Count);
            for (var i = 0; i < left.Count; i++) { Assert.InRange((left[i].End - right[i].End).Length, 0, 1e-9); Assert.InRange((left[i].OutgoingDirection - right[i].OutgoingDirection).Length, 0, 1e-11); }
        }
    }

    [Fact]
    public void IdealFaceCoatingsAffectActualMultipleReflectionPowerWithoutChangingTheGeometry()
    {
        // Isolate lossless face power from glass bulk absorption.
        var p = new RectangularLensletArrayParameters(2, 2, 4, 0, 0, 0, 0, 3, 3, "Air") { IdealCoatings = new([new(1, .8), new(2, .6)]) };
        var scene = Scene(p); var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with { LocalCoordinateSystem = new(new(0, 0, 10)) };
        var doc = new NonSequentialDocument("coatings", scene.Wavelengths, scene.Objects.Append(detector).ToArray(), traceSettings: scene.TraceSettings);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(new(.5, .5, -1), new(0, 0, 1), 550),
            SplittingMode: NonSequentialSplittingMode.FullFresnel, MinimumRelativeIntensity: 1e-12));
        Assert.Equal(.8 * .6 / (1 - .2 * .4), trace.Detectors.Single().TotalPowerWatts, 10);
        Assert.InRange(Math.Abs(trace.EnergyBalance.SourcePowerWatts - trace.EnergyBalance.AccountedPowerWatts), 0, 1e-11);
        Assert.True(trace.TotalSegmentCount > 4);
    }

    [Fact]
    public async Task NativeArrayRoundtripRetainsIdealCoatingsAndRequiresItsOwnFormatVersion()
    {
        var p = new RectangularLensletArrayParameters(2, 3, 4, 20, 0, 0, 0, 3, 2) { IdealCoatings = new([new(1, .9), new(2, .8)]) };
        var doc = Scene(p); using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("array.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var restored = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(JsonSerializer.Serialize<NonSequentialObjectParameters>(p), JsonSerializer.Serialize(restored.Objects.Single().Parameters));
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 55);
        Assert.Throws<InvalidDataException>(() => Scene(p with { Thickness = .01 }));
        Assert.Throws<InvalidDataException>(() => Scene(p with { FrontRadius = 1 }));
        Assert.Throws<InvalidDataException>(() => Scene(p with { CountX = 1001 }));
        Assert.Throws<InvalidDataException>(() => Scene(p with { IdealCoatings = new([new(4, .9)]) }));
    }

    [Fact]
    public void NativeAsphereAndLensletMappingsPreserveUnusedCellsAndRejectUnknownActiveTerms()
    {
        double[] values = [9, -1, 23, 4, 64, 32, 0]; var import = Parse("NSC_ASUR", values, "MIRROR"); Assert.True(import.CanApply, string.Join('\n', import.Diagnostics));
        var p = Assert.IsType<ConicSurfaceParameters>(import.Document!.Objects.Single().Parameters); Assert.Equal(4, p.InnerX); Assert.Equal(23, p.OuterY);
        values[4] = 123; values[5] = -12; Assert.Equal(p, Parse("NSC_ASUR", values, "MIRROR").Document!.Objects.Single().Parameters);
        values[6] = 1; Assert.False(Parse("NSC_ASUR", values, "MIRROR").CanApply);
        double[] array = [2, 3, 4, 50, 70, 20, 0, 0, 0, 3, 2]; Assert.True(Parse("NSC_LET2", array, "BK7").CanApply);
        array[9] = 3.5; Assert.False(Parse("NSC_LET2", array, "BK7").CanApply);
    }

    [Fact]
    public void AdditionalDiagnosticPassDoesNotTurnAnEmptyExternalInputIntoAnApplicableScene()
    {
        var import = ZemaxNonSequentialReader.Parse("MODE NSC\nUNIT MM\nWAVM 1 .55 1\nPWAV 1\n");
        Assert.False(import.CanApply); Assert.Null(import.Document); Assert.Contains(import.Diagnostics, d => d.Blocking && d.Code == "NoNscObjects");
    }

    [Fact]
    public void OriginalProjectorPreservesHiddenDrawingAndActiveDetectorFlagsInATraceableScene()
    {
        var import = ZemaxNonSequentialReader.Read(OriginalPath); Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
        Assert.Equal(File.ReadAllBytes(OriginalPath), import.OriginalBytes()); Assert.Equal(8, import.Objects.Count(o => o.MappedObject is not null));
        Assert.DoesNotContain(import.Diagnostics, d => d.Blocking);
        var doc = import.OpenDocument(); Assert.Equal(8, doc.Objects.Count); doc.RequireTraceableScene();
        Assert.False(doc.Objects[3].Visible); Assert.True(doc.Objects[3].Enabled);
        Assert.True(doc.TraceSettings.UsePolarization);
        Assert.Equal(NonSequentialDetectorMirroring.XYConservePower, ((DetectorRectangleParameters)doc.Objects[6].Parameters).Mirroring);
        Assert.Equal(1, Assert.IsType<DetectorRectangleParameters>(doc.Objects[6].Parameters).PolarizationComponent);
    }

    internal static string DeclaredControlText()
    {
        var original = File.ReadAllText(OriginalPath); const string unknown = "NSCS 4 0 0 0 2 1 0 0 1 0 0";
        Assert.Equal(1, original.Split(unknown).Length - 1);
        var control = original.Replace(unknown, "NSCS 4 0 0 0 2 0 0 0 1 0 0", StringComparison.Ordinal);
        // The original also requests a polarized detector component with mirroring.
        // Select total intensity in this geometry control. Keep the packaged source unchanged.
        const string component = "NSOD 16 1.000000000000E+00"; Assert.Equal(1, control.Split(component).Length - 1);
        return control.Replace(component, "NSOD 16 0.000000000000E+00", StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeclaredProjectorGeometryControlCompletesEverySavedRayWithNativeReopen()
    {
        // This modified control is separate from the original polarized projector test.
        var text = DeclaredControlText();
        var import = ZemaxNonSequentialReader.Parse(text); Assert.True(import.CanApply, string.Join('\n', import.Diagnostics)); var doc = import.Document!;
        Assert.Equal(2, doc.Objects.Count(o => o.Parameters is RectangularLensletArrayParameters));
        Assert.Equal(1_000_000, NonSequentialDocumentTracer.SourceRayCount(doc)); var progress = new SavedProgress();
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly) { Progress = progress });
        Assert.Equal(1_000_000, progress.Last!.LaunchedRays); Assert.Equal(2, trace.Detectors.Count); Assert.All(trace.Detectors, d => Assert.True(d.TotalPowerWatts > 0));
        Assert.InRange(Math.Abs(trace.EnergyBalance.SourcePowerWatts - trace.EnergyBalance.AccountedPowerWatts), 0, 1e-5);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("projector.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path); var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Null(reopened.ZemaxSource); Assert.Equal(1_000_000, NonSequentialDocumentTracer.SourceRayCount(reopened));
        var receipt = JsonSerializer.Serialize(new
        {
            Scope = "Modified geometry control with visible first detector and total-intensity second detector",
            OriginalSourceSha256 = ZemaxNonSequentialReader.Read(OriginalPath).SourceSha256,
            ControlSourceSha256 = import.SourceSha256,
            DeclaredSourceRays = 1_000_000,
            progress.Last.LaunchedRays,
            trace.TotalBranchCount,
            trace.TotalSegmentCount,
            trace.EnergyBalance,
            Detectors = trace.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts })
        }); output.WriteLine(receipt);
        if (Environment.GetEnvironmentVariable("OPTICAL_NSC_LENSLET_EVIDENCE") is { } directory) { Directory.CreateDirectory(directory); File.WriteAllText(Path.Combine(directory, "projector-control.json"), receipt); }
    }

    [Theory]
    [InlineData("MIRROR")]
    [InlineData("ABSORB")]
    public void TaperedCylinderImportsTheActualFrontAndBackRadiusForOpaqueMaterials(string material)
    {
        var import = Parse("NSC_CBLK", [1, 4, 2], material); Assert.True(import.CanApply, string.Join('\n', import.Diagnostics)); var doc = import.Document!;
        var p = Assert.IsType<StandardLensParameters>(doc.Objects.Single().Parameters); Assert.Equal(2, p.BackMechanicalRadius);
        var hit = NonSequentialDocumentTracer.CompileIntersections(doc).Intersect(new(new(3, 0, 2), new(-1, 0, 0), 550))!;
        Assert.Equal(1.5, hit.Position.X, 12); Assert.Equal(3, hit.FaceNumber); Assert.True(hit.Entering);
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: new(new(3, 0, 2), new(-1, 0, 0), 550)));
        var expected = 1d;
        if (material == "MIRROR")
        {
            var n = new System.Numerics.Complex(.7, 7); var cosine = 4 / Math.Sqrt(17);
            var q = System.Numerics.Complex.Sqrt(n * n - (1 - cosine * cosine));
            var rs = (cosine - q) / (cosine + q); var rp = (n * n * cosine - q) / (n * n * cosine + q);
            expected = (rs.Magnitude * rs.Magnitude + rp.Magnitude * rp.Magnitude) / 2;
        }
        Assert.Equal(expected, material == "MIRROR" ? trace.EnergyBalance.EscapedPowerWatts : trace.EnergyBalance.AbsorbedPowerWatts, 12);
    }
    private sealed class SavedProgress : IProgress<NonSequentialTraceProgress>
    { public NonSequentialTraceProgress? Last; public void Report(NonSequentialTraceProgress p) => Last = p; }
}
