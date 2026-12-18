using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.Tests;

public sealed class StrayLightLabOriginTests
{
    [Fact]
    public void FlatLandAbsorbsFromBothSidesAtTheEdgeSag()
    {
        var lens = OpticalAssemblyTests.Prescription(curved: true, glasses: 1);
        var scene = SequentialOpticalAssemblyConverter.ConvertMounted(lens, new Dictionary<int, double> { { 1, 10.5 }, { 2, 11 } });
        var group = Assert.IsType<OpticalAssemblyParameters>(scene.Objects[0].Parameters);
        double edge = 40 - Math.Sqrt(40 * 40 - 10.5 * 10.5);
        Assert.Equal(edge, group.EvaluateSurfacePoint(0, 1, 0).Z, 10);
        Assert.Equal(edge, group.RadialZBounds(0, 11, 12).Low, 8);
        foreach (var ray in new[] { OpticalAssemblyTests.Ray(11.5), OpticalAssemblyTests.Ray(11.5, 180, 2) })
        {
            var result = OpticalAssemblyTests.Trace(lens, scene, ray);
            OpticalAssemblyTests.Balanced(result);
            var hit = Assert.Single(Assert.Single(result.Branches).Segments);
            Assert.Equal(1, hit.FaceNumber);
            Assert.Equal(edge, hit.End.Z, 10);
            Assert.Equal(0, hit.SurfaceNormal.X, 10);
            Assert.Equal(0, result.Detectors.Single().TotalPowerWatts);
        }
        var central = OpticalAssemblyTests.Trace(lens, scene);
        Assert.Equal(OpticalAssemblyTests.Trace(lens, OpticalAssemblyTests.Scene(lens)).Detectors.Single().TotalPowerWatts,
            central.Detectors.Single().TotalPowerWatts, 12);
        Assert.Throws<InvalidDataException>(() => SequentialOpticalAssemblyConverter.ConvertMounted(lens, new Dictionary<int, double> { { 1, 9 } }));
    }

    [Theory]
    [InlineData("Double Gauss 28 degree field", StopStyle.Original)]
    [InlineData("Double Gauss 28 degree field", StopStyle.FixedFlare)]
    [InlineData("Double Gauss 28 degree field", StopStyle.Iris)]
    [InlineData("Even Asphere", StopStyle.Original)]
    [InlineData("Tessar lens using vignetting factors", StopStyle.Original)]
    [InlineData("Cooke 40 degree field", StopStyle.Original)]
    public async Task MountedDetectorOriginsReconcileAndReplay(string example, StopStyle style)
    {
        var reader = new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(SequentialExampleCatalog.Examples.Single(e => e.Category == "Objectives" && e.Name == example).FilePath);
        var model = new Housing(reader.CurrentOptic, new(Pixels: 24, StopStyle: style, IrisPercent: 75));
        Assert.True(model.ScanIssue == null, model.ScanIssue);
        var scan = ExternalScan.Run(model, new ScanPlan(0, 30, 10, Rays: 128, Cutoff: .0001));
        Assert.True(scan[0].DirectWatts > 0);
        Assert.Contains(scan[0].Sources, s => s.Origin == StrayOrigin.Ghost);
        foreach (var row in scan)
        {
            Assert.Equal(row.StrayHits, row.Sources.Sum(s => s.Hits));
            Assert.Equal(row.StrayWatts, row.Sources.Sum(s => s.Watts), 12);
            Assert.Equal(row.GhostWatts, row.Sources.Where(s => s.Origin == StrayOrigin.Ghost).Sum(s => s.Watts), 12);
            Assert.Equal(row.MechanicalWatts, row.Sources.Where(s => s.Origin == StrayOrigin.Mechanical).Sum(s => s.Watts), 12);
            Assert.Equal(row.TotalWatts, row.DirectWatts + row.StrayWatts, 12);
            Assert.Equal(row.Pst, row.Sources.Sum(s => s.Pst), 12);
            Assert.Equal(row.Energy.SourcePowerWatts, row.Energy.AccountedPowerWatts, 11);
            Assert.Equal(row.StrayWatts, row.StrayIrradiance.Sum() * Math.Pow(model.SensorWidth / 24, 2) * 1e-6, 12);
            if (row.StrayWatts > 0) Assert.Equal(1, row.Sources.Sum(s => s.Fraction), 10);
            Assert.Equal(row.Sources.OrderByDescending(s => s.Watts), row.Sources);
            Assert.All(row.Sources, s =>
            {
                Assert.InRange(s.RepresentativeWatts, 0, s.Watts);
                Assert.Equal(model.SensorZ, s.Representative.Points[^1].Z, 8);
                if (s.Origin is StrayOrigin.Mechanical or StrayOrigin.Ghost)
                    Assert.NotEmpty(s.Representative.Events);
            });
        }
        var csv = ExternalScan.SourcesCsv(scan);
        Assert.Equal(scan.Sum(r => r.Sources.Count) + 1, csv.Split(Environment.NewLine).Length);
        var folder = Environment.GetEnvironmentVariable("STRAY_LIGHT_CAPTURE");
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, $"{example}-{style}-sources.csv"), csv);
            await File.WriteAllTextAsync(Path.Combine(folder, $"{example}-{style}-scan.csv"), ExternalScan.Csv(scan));
        }
        if (style != StopStyle.FixedFlare) return;
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var scene = model.Illuminate(new(10, 0), 1, 64);
        var path = files.Path("land.staropt");
        await StarOptProjectStore.SaveAsync(new([model.Lens], 0, NonSequentialDocument: scene), path);
        var loaded = await StarOptProjectStore.LoadAsync(path);
        var replay = loaded.NonSequentialDocument!;
        var group = Assert.IsType<OpticalAssemblyParameters>(replay.Objects[0].Parameters);
        Assert.True(group.HasFlatLands);
        Assert.Equal(model.Assembly.Interfaces.Select(f => f.FlatLandStartMillimeters), group.Interfaces.Select(f => f.FlatLandStartMillimeters));
        var tracer = new NonSequentialDocumentTracer();
        var request = new NonSequentialDocumentTraceRequest(MinimumRelativeIntensity: .0001, SplittingMode: NonSequentialSplittingMode.FullFresnel);
        var first = tracer.Trace(scene, model.Lens.Materials, request);
        var again = tracer.Trace(replay, loaded.Configurations[0].Materials, request);
        Assert.Equal(first.EnergyBalance, again.EnergyBalance);
        Assert.Equal(first.Detectors.Single().TotalPowerWatts, again.Detectors.Single().TotalPowerWatts);
    }
}
