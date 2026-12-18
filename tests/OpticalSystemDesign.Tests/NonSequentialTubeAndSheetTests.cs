using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialTubeAndSheetTests(ITestOutputHelper output)
{
    internal static string OriginalPath => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential", "Ray splitting", "A simple brightness enhancement filter.ZMX");
    private static NonSequentialDocument Scene(NonSequentialObjectDefinition item) => new("control", [new("green", 550, 1, true)], [item]);

    [Theory]
    [InlineData(5, -1)]
    [InlineData(-5, -1)]
    [InlineData(20, 0)]
    [InlineData(5, -2)]
    [InlineData(0, 0)]
    [InlineData(1e10, 0)]
    public void CylindricalSheetHasExactConicHitsNormalsAndFiniteRectangularAperture(double radius, double conic)
    {
        var item = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.CylindricalSurface) with
        { Parameters = new CylindricalSurfaceParameters(radius, conic, 10, 4), LocalCoordinateSystem = new(new(3, -2, 7), 17, -23, 31) };
        var doc = Scene(item); var scene = NonSequentialDocumentTracer.CompileIntersections(doc);
        foreach (var x in new[] { -9d, 0, 9 }) foreach (var y in new[] { -3d, 0, 3 })
        {
            var z = radius == 0 ? 0 : y * y / radius / (1 + Math.Sqrt(1 - (1 + conic) * y * y / (radius * radius)));
            var ray = new RealRay(doc.ToWorldPoint(item.Id, new(x, y, -10)), doc.ToWorldDirection(item.Id, new(0, 0, 1)), 550);
            var h = scene.Intersect(ray)!; Assert.NotNull(h); Assert.False(h.IsSolid); Assert.Equal(z, h.LocalPosition.Z, 12);
            var localNormal = doc.ToLocalDirection(item.Id, h.Normal); var slope = radius == 0 ? 0 : y / (radius - (1 + conic) * z);
            Assert.Equal(0, localNormal.X, 10); Assert.Equal(-slope, localNormal.Y / localNormal.Z, 9);
            var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(DirectRay: ray));
            var s = trace.Branches.Single().Segments.Single(); var incoming = ray.Direction;
            var reflected = incoming - 2 * (incoming.X * h.Normal.X + incoming.Y * h.Normal.Y + incoming.Z * h.Normal.Z) * h.Normal;
            Assert.InRange((reflected - s.OutgoingDirection).Length, 0, 1e-10); Assert.Equal(1, trace.EnergyBalance.EscapedPowerWatts, 12);
        }
        Assert.Null(scene.Intersect(new(doc.ToWorldPoint(item.Id, new(10.1, 0, -10)), doc.ToWorldDirection(item.Id, new(0, 0, 1)), 550)));
        Assert.Null(scene.Intersect(new(doc.ToWorldPoint(item.Id, new(0, 4.1, -10)), doc.ToWorldDirection(item.Id, new(0, 0, 1)), 550)));
    }

    [Fact]
    public void TransverseRayTakesNearestRootAndNeverTheRemoteConicBranch()
    {
        var item = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.CylindricalSurface) with { Parameters = new CylindricalSurfaceParameters(5, -1, 10, 4) };
        var scene = NonSequentialDocumentTracer.CompileIntersections(Scene(item));
        var hit = scene.Intersect(new(new(0, -6, 1), new(0, 1, 0), 550))!; Assert.Equal(-Math.Sqrt(10), hit.LocalPosition.Y, 11);
        item = item with { Parameters = new CylindricalSurfaceParameters(5, 0, 10, 4) }; scene = NonSequentialDocumentTracer.CompileIntersections(Scene(item));
        Assert.Null(scene.Intersect(new(new(0, 0, 1), new(0, 0, 1), 550)));
        Assert.Throws<InvalidDataException>(() => Scene(item with { Parameters = new CylindricalSurfaceParameters(5, 0, 10, 6) }));
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(5, 1, false)]
    public void TubeSamplesActualLateralAreaAndUniformSolidAngle(double a, double b, bool front)
    {
        const int count = 24_000;
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceVolumeCylinder) with
        {
            Parameters = new SourceVolumeCylinderParameters(a, b, 8, AnalysisRayCount: count,
                AngularDistribution: NonSequentialVolumeSourceAngularDistribution.UniformSphere, SurfaceOnly: true, FrontOrigin: front)
        };
        var doc = Scene(source); var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(MaximumRetainedBranches: count));
        Assert.Equal(count, trace.Branches.Count); Assert.Equal(1, trace.EnergyBalance.AccountedPowerWatts, 9);
        Assert.All(trace.Branches, r =>
        {
            var p = r.FinalOrigin!.Value; Assert.Equal(1, p.X * p.X / (a * a) + p.Y * p.Y / (b * b), 10);
            Assert.InRange(p.Z, front ? 0 : -4, front ? 8 : 4);
        });
        var points = trace.Branches.Select(r => r.FinalOrigin!.Value).ToArray(); var dirs = trace.Branches.Select(r => r.FinalDirection!.Value).ToArray();
        Assert.InRange(Math.Abs(points.Average(p => p.Z) - (front ? 4 : 0)), 0, .06);
        Assert.InRange(Math.Abs(dirs.Average(p => p.Z)), 0, .02); Assert.InRange(Math.Abs(dirs.Average(p => p.Z * p.Z) - 1d / 3), 0, .015);
        var quadrature = Enumerable.Range(0, 10000).Select(i => (i + .5) * 2 * Math.PI / 10000).Select(t =>
            (Weight: Math.Sqrt(a * a * Math.Sin(t) * Math.Sin(t) + b * b * Math.Cos(t) * Math.Cos(t)), Value: Math.Cos(t) * Math.Cos(t))).ToArray();
        var expected = quadrature.Sum(q => q.Weight * q.Value) / quadrature.Sum(q => q.Weight);
        Assert.InRange(Math.Abs(points.Average(p => p.X * p.X / (a * a)) - expected), 0, .015);
        var faces = NonSequentialDisplayGeometry.LocalFaces(doc, source); Assert.Equal(32, faces.Length);
        Assert.All(faces.SelectMany(f => f), p => Assert.InRange(p.Z, front ? 0 : -4, front ? 8 : 4));
    }

    [Fact]
    public void ConformingEdgesPreserveFacetIdentityVolumeAndDoNotBridgeGapsOrOverlaps()
    {
        Vector3D[] v = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(0, 0, 1), new(.5, 0, 0)];
        NonSequentialMeshTriangle[] t = [new(0,2,1,7),new(0,4,3,8,MeshFacetInteraction.Reflect),
            new(4,1,3,8,MeshFacetInteraction.Reflect),new(0,3,2,9),new(1,2,3,10)];
        var raw = NonSequentialStlImporter.FromGeometry(v, t, "tetra", "control"); Assert.False(raw.IsClosed);
        var m = NonSequentialStlImporter.FromGeometry(v, t, "tetra", "control", conformBoundaryEdges: true);
        Assert.True(m.IsClosed); Assert.True(m.IsConnected); Assert.True(m.IsManifold); Assert.True(m.IsOrientable); Assert.False(m.HasSelfIntersections);
        Assert.Equal(1d / 6, m.SignedVolumeCubicMillimeters, 12);
        var geometry = m.GetGeometry(); Assert.Equal(new[] { 7, 8, 9, 10 }, geometry.Triangles.Select(t => t.FaceNumber).Distinct().Order());
        Assert.All(geometry.Triangles.Where(t => t.FaceNumber == 8), t => Assert.Equal(MeshFacetInteraction.Reflect, t.Interaction));
        v[4] = new(.5, 0, 1e-6); var gap = NonSequentialStlImporter.FromGeometry(v, t, "gap", "control", conformBoundaryEdges: true); Assert.False(gap.IsClosed);
        var overlap = NonSequentialStlImporter.FromGeometry([new(0, 0, 0), new(2, 0, 0), new(0, 2, 0), new(.5, .5, 0), new(2, .5, 0), new(.5, 2, 0)],
            [new(0, 1, 2), new(3, 4, 5)], "overlap", "control", conformBoundaryEdges: true); Assert.True(overlap.HasSelfIntersections);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task NativeFeatureGatesPreserveEvenDisabledSheetsAndTubeFlags(int feature)
    {
        var item = feature == 0 ? NonSequentialObjectDefinition.Create(NonSequentialObjectKind.CylindricalSurface) :
            NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceVolumeCylinder) with { Parameters = new SourceVolumeCylinderParameters(SurfaceOnly: feature == 1, FrontOrigin: feature == 2) };
        var doc = Scene(item with { Enabled = false }); using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("feature.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        Assert.Equal(JsonSerializer.Serialize(item.Parameters), JsonSerializer.Serialize(reopened.Objects.Single().Parameters));
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 53);
    }

    [Fact]
    public async Task OriginalSourceCompletesEverySavedRayWithActualDetectorPowerAndNativeReopen()
    {
        var import = ZemaxNonSequentialReader.Read(OriginalPath); Assert.True(import.CanApply, string.Join('\n', import.Diagnostics));
        Assert.Equal(File.ReadAllBytes(OriginalPath), import.OriginalBytes()); var doc = import.Document!;
        var source = Assert.IsType<SourceVolumeCylinderParameters>(doc.Objects[0].Parameters); Assert.True(source.SurfaceOnly); Assert.True(source.FrontOrigin);
        var sheet = Assert.IsType<CylindricalSurfaceParameters>(doc.Objects[1].Parameters); Assert.Equal(5, sheet.Radius); Assert.Equal(-1, sheet.Conic);
        var mesh = doc.MeshAssets.Single(); Assert.True(mesh.IsClosed); Assert.False(mesh.HasSelfIntersections); Assert.Equal(8012, mesh.TriangleCount);
        var expected = NonSequentialDocumentTracer.SourceRayCount(doc); Assert.Equal(1_000_000, expected); var progress = new SavedCountProgress();
        var trace = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly) { Progress = progress });
        Assert.Equal(expected, progress.Last!.LaunchedRays); Assert.True(trace.Detectors.Single().TotalPowerWatts > 0);
        Assert.InRange(Math.Abs(trace.EnergyBalance.SourcePowerWatts - trace.EnergyBalance.AccountedPowerWatts), 0, 1e-8);
        using var files = new CameraSensorFileTests.TemporaryFiles(); var path = files.Path("original.staropt"); await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var reopened = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!; Assert.Equal(mesh.Sha256, reopened.MeshAssets.Single().Sha256);
        Assert.Null(doc.ZemaxSource); Assert.Null(reopened.ZemaxSource); Assert.Equal(expected, NonSequentialDocumentTracer.SourceRayCount(reopened));
        Assert.True(source.Physics!.PositiveTimePhaseConvention);
        Assert.True(Assert.IsType<SourceVolumeCylinderParameters>(reopened.Objects[0].Parameters).Physics!.PositiveTimePhaseConvention);
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 62);
        output.WriteLine(JsonSerializer.Serialize(new
        {
            import.FileName,
            import.SourceSha256,
            SavedSourceRays = expected,
            LaunchedRays = progress.Last.LaunchedRays,
            trace.TotalBranchCount,
            trace.TotalSegmentCount,
            trace.EnergyBalance,
            mesh.VertexCount,
            mesh.TriangleCount,
            Detector = trace.Detectors.Select(d => new { d.DetectorName, d.TotalPowerWatts })
        }));
    }
    [Fact]
    public void NativeParameterMappingUsesDocumentedFieldsAndRejectsUnimplementedSemantics()
    {
        ZemaxNscImportResult Parse(string type, double[] p, string material = "MIRROR", string unit = "MM", bool displaceUnused = false) =>
            ZemaxNonSequentialReader.Parse($"MODE NSC\nUNIT {unit}\nWAVM 1 .55 1\nSURF 1\nNSOH {type} 0 0\nNSOP 0 0 0 0 0 0 {material}\n" +
                string.Join('\n', p.Select((v, i) => $"NSOD {(displaceUnused && i == 2 ? 15 : i + 1)} {v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} 0")));
        double[] p = [100, 11, 8, 10, 0, 5, -1, 0, 0, 0, 0, 0, 0, 0];
        var imported = Parse("NSC_TSUR", p); Assert.True(imported.CanApply, string.Join('\n', imported.Diagnostics));
        var baseline = imported.Document!.Objects.Single().Parameters;
        Assert.False(Parse("NSC_TSUR", p, displaceUnused: true).CanApply);
        p[2] = 1000; p[3] = -123; Assert.Equal(baseline, Parse("NSC_TSUR", p).Document!.Objects.Single().Parameters);
        p[4] = 1; Assert.False(Parse("NSC_TSUR", p).CanApply); p[4] = 0;
        p[7] = .001; Assert.False(Parse("NSC_TSUR", p).CanApply); p[7] = 0;
        Assert.False(Parse("NSC_TSUR", p, "BK7").CanApply);
        var inches = Parse("NSC_TSUR", p, unit: "IN"); Assert.True(inches.CanApply, string.Join('\n', inches.Diagnostics));
        Assert.Equal(127, ((CylindricalSurfaceParameters)inches.Document!.Objects.Single().Parameters).Radius, 10);
        double[] tube = [20, 1000, 1, 1, 0, 10, 2]; Assert.True(Parse("NSC_STUB", tube, "").CanApply);
        tube[0] = 20.5; Assert.False(Parse("NSC_STUB", tube, "").CanApply); tube[0] = 20;
        tube[4] = 1; Assert.False(Parse("NSC_STUB", tube, "").CanApply);
    }

    private sealed class SavedCountProgress : IProgress<NonSequentialTraceProgress>
    { public NonSequentialTraceProgress? Last; public void Report(NonSequentialTraceProgress p) => Last = p; }
}
