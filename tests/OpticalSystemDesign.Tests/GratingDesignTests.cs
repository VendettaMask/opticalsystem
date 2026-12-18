using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class GratingDesignTests
{
    [Theory]
    [InlineData(false, 1, 30)]
    [InlineData(true, 1, 30)]
    [InlineData(true, -1, -30)]
    public void G01PeriodRoundTripsWithSignedOrders(bool reflect, int m, double angle)
    {
        var design = new GratingDesign(Order: m, Reflective: reflect);
        var d = design.SolvePeriod(angle);
        Assert.Equal(1, d, 12);
        var target = (design with { PeriodUm = d }).Simulate().Target;
        Assert.Equal(angle, target.AngleDeg!.Value, 10);
        Assert.Equal(reflect ? -1 : 1, Math.Sign(target.Z!.Value));
        Assert.Throws<InvalidDataException>(() => (design with { Order = 0 }).SolvePeriod(angle));
        Assert.Throws<InvalidDataException>(() => design.SolvePeriod(-angle));
    }

    [Fact]
    public void G02CutoffHasThreeDistinctStates()
    {
        var design = new GratingDesign(PeriodUm: 1, Order: 2, Start: 499, End: 501, Samples: 3);
        var result = design.Simulate();
        Assert.Equal(new[] { OrderState.Propagating, OrderState.Grazing, OrderState.Evanescent }, result.Sweep.Select(r => r.State));
        Assert.Equal(new double?[] { null, -90, -30, 0, 30, 90, null },
            result.Orders.Select(r => r.AngleDeg is double a ? Math.Round(a, 9) : (double?)null));
        Assert.Null(result.Sweep[2].Z);
        Assert.Null(result.Sweep[1].EfficiencyPercent);
    }

    [Fact]
    public void G03RefractionAndObliqueIncidence()
    {
        var result = new GratingDesign(PeriodUm: 1, IncidenceDeg: 30, OutputIndex: 1.5, OrderLimit: 1).Simulate();
        Assert.Equal(new[] { 0, 19.471221, 41.810315 }, result.Orders.Select(r => Math.Round(r.AngleDeg!.Value, 6)));
        Assert.All(result.Orders, r => Assert.Null(r.EfficiencyPercent));
        Assert.Equal(PhaseScreenLimit.Media, new GratingDesign(OutputIndex: 1.5).Simulate().Target.Limit);
    }

    [Fact]
    public void G04WavelengthSweepUsesAbsoluteWavelengths()
    {
        var s = GratingDesign.Spectrometer.Simulate().Sweep;
        Assert.Equal(17.457603, s[50].AngleDeg!.Value, 6);
        Assert.Equal(18.614551, s[66].AngleDeg!.Value, 6);
        Assert.Equal(22.954499, s[125].AngleDeg!.Value, 6);
    }

    [Fact]
    public void G05SubwavelengthOrdersCannotFallBackToSpecular()
    {
        var result = GratingDesign.Subwavelength.Simulate();
        Assert.Equal(0, Assert.Single(result.Orders, r => r.State == OrderState.Propagating).Order);
        Assert.All(result.Orders, r => Assert.Null(r.EfficiencyPercent));
        Assert.All(result.Orders.Where(r => r.Order != 0), r => Assert.Null(r.AngleDeg));
        Assert.Equal(PhaseScreenLimit.Pitch, result.Target.Limit);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(500, 50)]
    [InlineData(500, 25)]
    [InlineData(375, 62.5)]
    public void S01ToS03CompareWithIndependentComplexQuadrature(double depth, double duty)
    {
        var result = new GratingDesign(DepthNm: depth, DutyPercent: duty).Simulate();
        foreach (var order in result.Orders)
        {
            Complex sum = Complex.Zero;
            const int n = 32768;
            for (int i = 0; i < n; i++)
            {
                var x = (i + .5) / n;
                var opd = x < duty / 100 ? .5 * depth : 0;
                sum += Complex.FromPolarCoordinates(1, 2 * Math.PI * (opd / 500 - order.Order * x));
            }
            Assert.InRange(Math.Abs(100 * Math.Pow(sum.Magnitude / n, 2) - order.EfficiencyPercent!.Value), 0, .000001);
        }
        if (depth == 500 && duty == 50)
        {
            Assert.Equal(2.865984, result.Target.AngleDeg!.Value, 6);
            Assert.Equal(81.056947, result.Orders.Where(r => Math.Abs(r.Order) <= 1).Sum(r => r.EfficiencyPercent!.Value), 6);
        }
    }

    [Fact]
    public void S04DepthSweepMatchesRepeatedSinglePoints()
    {
        var d = new GratingDesign(Order: 0, Scan: GratingScan.Depth, Start: 0, End: 1000, Samples: 5);
        var sweep = d.Simulate().Sweep;
        Assert.Equal(new[] { 100d, 50, 0, 50, 100 }, sweep.Select(r => Math.Round(r.EfficiencyPercent!.Value, 9)));
        foreach (var row in sweep) Assert.Equal(row, (d with { DepthNm = row.DepthNm }).Simulate().Target);
    }

    [Fact]
    public async Task U02ReloadAndExportPreserveUnitsAndUnavailableResults()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("sample.grating.json");
        var csv = files.Path("sample.csv");
        var design = new GratingDesign(PeriodUm: 1, Order: 2, Start: 499, End: 501, Samples: 3);
        await GratingFiles.SaveAsync(path, design);
        var restored = await GratingFiles.LoadAsync(path);
        Assert.Equal(design, restored.Design);
        Assert.Equal(design.Simulate().Orders.ToArray(), restored.Orders.ToArray());
        await GratingFiles.ExportAsync(csv, restored);
        var lines = await File.ReadAllLinesAsync(csv);
        Assert.Equal(11, lines.Length);
        Assert.All(lines, l => Assert.Equal(19, l.Split(',').Length));
        Assert.Contains("499", lines[^3]);
        Assert.Contains(",Grazing,90,1,0,,Pitch", lines[^2]);
        Assert.EndsWith(",Evanescent,,,,,Pitch", lines[^1]);
        await GratingFiles.ExportAsync(csv, new GratingDesign().Simulate());
        Assert.Equal(40.528473, double.Parse((await File.ReadAllLinesAsync(csv))[5].Split(',')[17], CultureInfo.InvariantCulture), 6);
        if (Environment.GetEnvironmentVariable("OPTICAL_LAB_CAPTURE") is { } folder)
        {
            var sample = Path.Combine(folder, "splitter.grating.json");
            await GratingFiles.SaveAsync(sample, new(Scan: GratingScan.Depth, Start: 0, End: 1000, Samples: 101));
            var measured = await GratingFiles.LoadAsync(sample);
            Assert.Equal(40.528473, measured.Target.EfficiencyPercent!.Value, 6);
            await GratingFiles.ExportAsync(Path.Combine(folder, "splitter.csv"), measured);
        }
        await File.WriteAllTextAsync(path, """{"Model":"binary-phase-screen-v1","Design":{}}""");
        await Assert.ThrowsAsync<InvalidDataException>(() => GratingFiles.LoadAsync(path));
        await File.WriteAllTextAsync(path, """{"Model":"future","Design":{}}""");
        await Assert.ThrowsAsync<InvalidDataException>(() => GratingFiles.LoadAsync(path));
    }

    [Fact]
    public void U02RejectsInvalidDrafts()
    {
        GratingDesign d = new();
        foreach (var bad in new[] { d with { PeriodUm = 0 }, d with { DepthNm = -1 }, d with { DutyPercent = 101 },
            d with { WavelengthNm = double.NaN }, d with { Samples = 2002 }, d with { Order = -4 }, d with { End = 0 } })
            Assert.Throws<InvalidDataException>(() => bad.Simulate());
    }

    [Theory]
    [InlineData(true, 0, 1)]
    [InlineData(false, 0, 1)]
    [InlineData(false, 20, 1.5)]
    [InlineData(true, -15, 1.5)]
    public void U03PropagatingOrdersMatchBothTracingModes(bool reflect, double alpha, double n)
    {
        var d = new GratingDesign(PeriodUm: 3, IncidenceDeg: alpha, Reflective: reflect, OutputIndex: n);
        var k = new Vector3D(0, Math.Sin(alpha * Math.PI / 180), Math.Cos(alpha * Math.PI / 180));
        var normal = new Vector3D(0, 0, 1);
        foreach (var row in d.Simulate().Orders)
        {
            var model = new RuledGratingInteractionModel(1 / d.PeriodUm, row.Order, reflect);
            var seq = model.Interact(new RealRay(new(0, 0, 0), k, 500),
                new SurfaceInteractionContext(normal, 1, n, 500, reflect, new PlaneGeometry())).Ray.Direction;
            var nsc = new NonSequentialRuledGrating(1 / d.PeriodUm, row.Order)
                .Diffract(k, normal, 0, 500, 1, n, row.Order, reflect).Direction;
            Assert.Equal(row.Y!.Value, seq.Y, 12); Assert.Equal(row.Z!.Value, seq.Z, 12);
            Assert.Equal(row.Y.Value, nsc.Y, 12); Assert.Equal(row.Z.Value, nsc.Z, 12);
        }
    }
}
