using System.Text.Json;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Serialization;
using Dto = OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialBooleanScatterTests
{
    internal static string Source => NonSequentialExampleCatalog.Examples.Single(e =>
        e.RelativePath.StartsWith("Geometry Creation/Boolean Example 3", StringComparison.Ordinal)).FilePath;
    private static NonSequentialDocument Open()
    {
        var read = ZemaxNonSequentialReader.Read(Source);
        Assert.True(read.CanApply, string.Join("\n", read.Diagnostics));
        var doc = read.Document!;
        var grating = doc.Objects[1];
        Assert.False(grating.Enabled);
        Assert.True(grating.Parameters.LambertianSettings!.ReflectiveGrating);
        Assert.Null(doc.Objects[3].Parameters.LambertianSettings);
        return doc;
    }

    // Same incident ray as the independent noScatter and zero-fraction ZRD controls.
    private static NonSequentialDocumentTraceResult Probe(NonSequentialDocument doc) =>
        new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials, new(
            DirectRay: new(new(-2.019863766507033, 2.2869275439305037, 0), new(0, 0, 1), 550),
            SplittingMode: NonSequentialSplittingMode.FullFresnel, RandomSeed: 12));

    [Fact]
    public void SobolEllipseReservesWavelengthAndPreservesTheOrdinaryRandomPath()
    {
        var doc = Open();
        var source = doc.Objects[0];
        var ellipse = Assert.IsType<SourceEllipseParameters>(source.Parameters);
        Assert.True(NonSequentialSobolSource.UsesEllipseTransform(ellipse));
        Assert.False(NonSequentialSobolSource.UsesEllipseTransform(ellipse with { MinimumXHalfWidthMillimeters = .5, MinimumYHalfWidthMillimeters = .5 }));
        Assert.False(NonSequentialSobolSource.UsesEllipseTransform(ellipse with { AngularDistribution = NonSequentialSurfaceSourceAngularDistribution.Cosine }));
        foreach (var wave in new[] { 0, 1 })
        {
            doc.Replace(source.Id, source with { Parameters = ellipse with { WavelengthNumber = wave } });
            var rays = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
                new(RayCountOverride: 4, RandomSeed: 1)).Branches.Where(b => b.Level == 0).ToArray();
            Assert.Equal(4, rays.Length);
            Assert.Equal(new Vector3D(0, 0, 0), rays[0].Segments[0].Start);
            Assert.Equal(-2.019863766507033, rays[1].Segments[0].Start.X, 6);
            Assert.Equal(2.2869275439305037, rays[1].Segments[0].Start.Y, 6);
        }
        var ordinary = ellipse with { WavelengthNumber = 1, Physics = ellipse.Physics! with { UseSobolSampling = false } };
        doc.Replace(source.Id, source with { Parameters = ordinary });
        var first = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials,
            new(RayCountOverride: 1, RandomSeed: 42)).Branches.First().Segments[0].Start;
        var random = new Random(42);
        var radius = 5 * Math.Sqrt(random.NextDouble());
        var angle = random.NextDouble() * 2 * Math.PI;
        Assert.Equal(radius * Math.Cos(angle), first.X, 12);
        Assert.Equal(radius * Math.Sin(angle), first.Y, 12);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-2)]
    public void OrderRouletteUsesDistinctStratifiedDimensionsWithoutTraversalState(int seed)
    {
        var starts = new HashSet<double>();
        for (var order = -3; order <= 3; order++)
        {
            var stream = NonSequentialSobolSource.ForOrder(seed, order);
            var bins = new HashSet<int>();
            for (var i = 1022; i >= 0; i--)
            {
                stream.BeginRay(i, 3);
                Assert.True(bins.Add((int)(stream.NextDouble() * 1024)));
            }
            stream.BeginRay(9, 3);
            var u = stream.NextDouble();
            Assert.True(starts.Add(u));
            stream.BeginRay(9, 3);
            Assert.Equal(u, stream.NextDouble());
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public void GratingControlsTheEntireReflectiveSplit(double fraction, bool enabled)
    {
        var doc = Open();
        doc.TraceSettings = doc.TraceSettings with { TraceSurfaceScattering = enabled };
        var item = doc.Objects[1];
        var settings = new NonSequentialLambertianSettings([new(1, fraction, 5, true)], true);
        doc.Replace(item.Id, item with { Parameters = item.Parameters with { LambertianSettings = settings } });
        var result = Probe(doc);
        Assert.Equal(4, result.TotalBranchCount);
        var children = result.Branches.Where(b => b.Level == 1).OrderBy(b => b.Id).ToArray();
        Assert.Equal(3, children.Length);
        var expected = new Vector3D[]
        {
            new(.1326177638993536, -.20515231329208955, -.9697035923668839),
            new(.13327890490675248, -.15090086950925322, -.9795231804751781),
            new(.13373621686422055, -.09641864666286346, -.9863154003028383)
        };
        for (int i = 0; i < 3; i++)
        {
            var hit = children[i].Segments[0];
            Assert.Equal(doc.Objects[3].Id, hit.ObjectId);
            Assert.Equal(i == 1 ? .2 : .4, hit.Intensity, 11);
            Assert.Equal(4.844835212892734, hit.CumulativeOpticalPathLength, 9);
            if (enabled && fraction == 1) Assert.Equal(RayInteractionKind.DiffuseReflection, hit.InteractionKind);
            else
            {
                Assert.Equal(RayInteractionKind.Reflected, hit.InteractionKind);
                Assert.InRange((hit.OutgoingDirection - expected[i]).Length, 0, 1e-10);
                Assert.Equal(doc.Objects[5].Id, children[i].Segments[1].ObjectId);
            }
        }
        Assert.Equal(1, result.EnergyBalance.AccountedPowerWatts, 10);
    }

    [Fact]
    public async Task EditParentAndReopenPreserveTheInheritedBoundary()
    {
        using var app = WorkbenchApplication.Create("blank");
        app.Modes.SwitchTo(Dto.OpticalWorkbenchMode.NonSequential);
        await app.Documents.OpenAsync(Source);
        await app.NonSequentialAnalysis.PrepareLayoutSessionAsync();
        var scene = await app.Visualization.BuildSceneAsync(Dto.SceneDimension.ThreeDimensional);
        Assert.Contains(scene.ThreeDimensional!.Surfaces, s => s.SurfaceNumber == 4);
        Assert.NotEmpty(scene.ThreeDimensional.Rays);
        var parent = app.NonSequential.GetDocument().Objects[1];
        var next = parent.Parameters with { LambertianSettings = new([new(1, 1, 3, true)], true) };
        app.NonSequential.UpdateObject(NonSequentialOrganizationTests.Update(parent) with { Parameters = next });
        Assert.True(app.Documents.Undo());
        Assert.Equal(.4, app.NonSequential.GetDocument().Objects[1].Parameters.LambertianSettings!.Faces[0].Fraction);
        Assert.True(app.Documents.Redo());
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("edited.staropt");
        await app.Documents.SaveAsync(path);
        var saved = (await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!;
        var hits = Probe(saved).Branches.Where(b => b.Level == 1).ToArray();
        Assert.Equal(3, hits.Length);
        Assert.All(hits, b => Assert.Equal(RayInteractionKind.DiffuseReflection, b.Segments[0].InteractionKind));
        NonSequentialGaussianScatteringTests.RejectDowngrade(path, 71);
    }

    private sealed class OrderAudit : INonSequentialTraceSink
    {
        public int Launched { get; private set; }
        public int Hits { get; private set; }
        public int Orders { get; private set; }
        public int Diffuse { get; private set; }
        public double FirstOrderSum { get; private set; }
        public int SecondaryBranches { get; private set; }
        public void OnBranch(NonSequentialRayBranch branch)
        {
            if (branch.Level == 0)
            {
                Launched++;
                if (branch.TerminationReason == NonSequentialTerminationReason.Split) Hits++;
            }
            else if (branch.Level == 1)
            {
                Orders++;
                var hit = branch.Segments[0];
                FirstOrderSum += hit.Intensity;
                if (hit.InteractionKind == RayInteractionKind.DiffuseReflection) Diffuse++;
            }
            else SecondaryBranches++;
        }
    }

    [Fact]
    public async Task FullOriginalAndReloadHaveIdenticalDetectorArrays()
    {
        var doc = Open();
        Assert.Equal(1000000, NonSequentialDocumentTracer.SourceRayCount(doc));
        Assert.Equal(.001, doc.TraceSettings.MinimumRelativeIntensity);
        var audit = new OrderAudit();
        NonSequentialDocumentTraceResult Run(NonSequentialDocument source, OrderAudit? sink = null) => new NonSequentialDocumentTracer()
            .Trace(source, Optic.CreateBlank().Materials, new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly), sink);
        var before = Run(doc, audit);
        Assert.Equal(2, before.Detectors.Count);
        Assert.All(before.Detectors, detector => Assert.True(detector.TotalPowerWatts > 0));
        Assert.InRange(Math.Abs(before.EnergyBalance.AccountedPowerWatts - 1), 0, 1e-8);
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("native.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), path);
        var after = Run((await StarOptProjectStore.LoadAsync(path)).NonSequentialDocument!);
        Assert.Equal(before.TotalBranchCount, after.TotalBranchCount);
        Assert.Equal(before.EnergyBalance, after.EnergyBalance);
        Assert.Equal(JsonSerializer.Serialize(before.Detectors), JsonSerializer.Serialize(after.Detectors));
        var folder = Environment.GetEnvironmentVariable("OPTICAL_BOOLEAN_SCATTER_EVIDENCE");
        if (!string.IsNullOrEmpty(folder))
            await File.WriteAllTextAsync(Path.Combine(folder, "core.json"),
                JsonSerializer.Serialize(new { before.TotalBranchCount, before.EnergyBalance, before.Detectors, audit }));
        Assert.Equal(1_000_000, audit.Launched);
        Assert.Equal(3 * audit.Hits, audit.Orders);
        Assert.InRange((double)audit.Diffuse / audit.Orders, .398, .402);
        Assert.Equal(audit.Hits / 1_000_000d, audit.FirstOrderSum, 9);
        // No power may be dropped for any reason other than the original NSCD cutoff.
        Assert.Equal(before.EnergyBalance.BelowMinimumIntensityWatts, before.EnergyBalance.TruncatedPowerWatts);
    }
}
