using System.Globalization;
using System.Runtime.Intrinsics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoPmlTests
{
    private static NanoScene Plate => NanoScene.Example with
    {
        Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false,
        IncidenceDegrees = 80, AzimuthDegrees = 145, MonitorZ = 847.5, TimeWindowFs = 100,
        Pml = new(320, 1e-12, 2)
    };

    [Fact]
    public void PhysicalThicknessIsIndependentOfGridAndOldProjectsKeepTheOriginalMesh()
    {
        var scene = Plate with { MeshStep = 20, CheckMesh = true, Pml = new(315) };
        var (fine, coarse) = NanoFdtd.PlanPair(new NanoUnitCell(scene));
        Assert.Equal(315, fine.Mesh.PmlThicknessNm);
        Assert.Equal(315, coarse!.Mesh.PmlThicknessNm);
        Assert.Equal(32, fine.Pml);
        Assert.Equal(16, coarse.Pml);
        var auto = NanoFdtd.Plan(new NanoUnitCell(Plate with { Pml = null }));
        Assert.Equal(160, auto.Mesh.PmlThicknessNm);
        var explicitDefault = NanoFdtd.Plan(new NanoUnitCell(Plate with { Pml = new(160) }));
        Assert.Equal(auto.Mesh, explicitDefault.Mesh);
        Assert.Equal(auto.Source, explicitDefault.Source);
        Assert.Equal(auto.Nz, explicitDefault.Nz);
        Assert.Equal(NanoMeepPml.Layers(100, 16, 10, 4, false),
            NanoMeepPml.Layers(100, 16, 10, 4, false, new(160)));
    }

    [Fact]
    public void NonintegralThicknessRoundsPenetrationButPreservesTheQuadraticProfileScale()
    {
        var e = NanoMeepPml.Layers(32, 5, 10, 4, false, new(43, 1e-12, 2));
        var h = NanoMeepPml.Layers(32, 5, 10, 4, true, new(43, 1e-12, 2));
        double u = 5d / 43;
        Assert.Equal(-Math.Log(1e-12) * 3 * 4 / (8 * 43) * u * u, e[4].Sigma, 14);
        Assert.Equal(1 + 4 * u * u * u, e[4].Kappa, 14);
        Assert.Equal(1, e[4].KappaW);
        Assert.Equal(e[4].Kappa, h[4].KappaW);
        Assert.Equal(e[4].Kappa, e[27].Kappa);
        Assert.False(e[5].Active);
    }

    [Fact]
    public void StretchedTangentialAndLongitudinalUpdatesAgreeAcrossAllLaneWidths()
    {
        var layer = new NanoMeepPml(.25, .125, 1.75, 2);
        double x = 4, y = 8, z = 9, fu = 5, fw = 8;
        layer.Update(ref x, ref y, ref z, ref fu, ref fw, 2, -1, -4);
        Assert.Equal((4d, 5.5, 2.5, 7d, 4d), (x, y, z, fu, fw));
        var scale = Vector256.Create(1d, -1d, 2d, -2d);
        var a = scale * 4;
        var b = scale * 8;
        var c = scale * 9;
        var u = scale * 5;
        var w = scale * 8;
        var (aa, bb, cc, uu, ww) = (a.GetLower(), b.GetLower(), c.GetLower(), u.GetLower(), w.GetLower());
        var pair = scale.GetLower();
        layer.Update(ref a, ref b, ref c, ref u, ref w, scale * 2, -scale, scale * -4);
        layer.Update(ref aa, ref bb, ref cc, ref uu, ref ww, pair * 2, -pair, pair * -4);
        Assert.Equal((scale * x, scale * y, scale * z, scale * fu, scale * fw), (a, b, c, u, w));
        Assert.Equal((pair * x, pair * y, pair * z, pair * fu, pair * fw), (aa, bb, cc, uu, ww));
    }

    [Fact]
    public void InvalidOrUnsampledProfilesDoNotSilentlyDisablePml()
    {
        foreach (var p in new NanoPmlOptions[] { new(0), new(double.NaN), new(160, 0), new(160, 1),
            new(160, double.NaN), new(160, 1e-15, .5), new(160, 1e-15, double.PositiveInfinity), new(2) })
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(Plate with { Pml = p }));
        Assert.Equal(5, NanoSpectrumSolver.PlanMesh(Plate with { Pml = new(2), AutoMesh = true }).Step);
    }

    [Fact]
    public async Task CustomPmlRoundTripsAndCannotBeMislabelledAsALegacyProject()
    {
        string file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var scene = Plate with { S4 = new NanoS4Options(NanoS4Form.Subpixel) };
            await NanoSceneFile.SaveAsync(file, scene);
            var text = await File.ReadAllTextAsync(file);
            Assert.Contains("micro-optics-scene-v7", text);
            var loaded = await NanoSceneFile.LoadAsync(file);
            Assert.Equal(scene.Pml, loaded.Pml);
            Assert.Equal(scene.S4, loaded.S4);
            await File.WriteAllTextAsync(file, text.Replace("scene-v7", "scene-v6"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(file));
            await NanoSceneFile.SaveAsync(file, scene with { Pml = null });
            Assert.Contains("micro-optics-scene-v6", await File.ReadAllTextAsync(file));
            Assert.Null((await NanoSceneFile.LoadAsync(file)).Pml);
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData(450)]
    [InlineData(600)]
    [InlineData(750)]
    public async Task LongPulsePlateProjectMatchesNativeMeepForBothPolarizations(int nm)
    {
        var root = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), "validation", "rechecks", "2026-12-30");
        var scene = await NanoSceneFile.LoadAsync(Path.Combine(root, "micro-meep", "plate-80.micro.json"));
        var cell = new NanoUnitCell(scene);
        var grid = NanoFdtd.Plan(cell);
        var sample = Assert.Single(NanoFdtd.ScanBloch(cell, grid, null, [nm], null, default));
        Assert.True(sample.Resolved);
        var review = sample.OriginalSample().BlochReview!;
        var rows = File.ReadLines(Path.Combine(root, "meep-sources", "long.csv")).Skip(1)
            .Select(line => line.Split(',')).Where(r => int.Parse(r[0], CultureInfo.InvariantCulture) == nm).ToArray();
        foreach (var (pol, window) in new[] { ("p", review.P), ("s", review.S) })
        {
            var row = Assert.Single(rows, r => r[1] == pol);
            Assert.True(window.Stable);
            Assert.Equal(int.Parse(row[2], CultureInfo.InvariantCulture), grid.AirSteps);
            Assert.Equal(int.Parse(row[3], CultureInfo.InvariantCulture), window.Steps);
            Assert.Equal(double.Parse(row[6], CultureInfo.InvariantCulture), window.MonitorT, 11);
            Assert.Equal(double.Parse(row[7], CultureInfo.InvariantCulture), window.MonitorR, 11);
        }
    }

    [Fact]
    public void ReproducingOriginalMeepAtGrazingIncidenceDoesNotCertifyConvergence()
    {
        // validation/rechecks/2026-12-30/micro-meep/native/meep.csv, case 03.
        var cell = new NanoUnitCell(Plate);
        var grid = NanoFdtd.Plan(cell);
        Assert.Equal(14847, grid.AirSteps);
        var sample = Assert.Single(NanoFdtd.ScanBloch(cell, grid, null, [600], null, default));
        Assert.False(sample.Resolved);
        var w = sample.OriginalSample().BlochReview!;
        Assert.Equal(13994, w.P.Steps);
        Assert.Equal(13994, w.S.Steps);
        Assert.False(w.P.Stable);
        Assert.False(w.S.Stable);
        Assert.True(w.S.Issues.HasFlag(NanoTimeIssue.IncidentMismatch));
        Assert.True(w.S.Issues.HasFlag(NanoTimeIssue.FieldDrift));
        Assert.True(w.S.Issues.HasFlag(NanoTimeIssue.OrderDrift));
        Assert.False(w.P.Issues.HasFlag(NanoTimeIssue.IncidentMismatch));
        Assert.InRange(w.S.IncidentMismatch, .088, .09);
        Assert.Contains("p/s ", OpticalSystemDesign.App.Laboratories.MicroOpticsWindow.PulseReason(sample));
        Assert.Equal(.6804369731911648, w.P.MonitorT, 11);
        Assert.Equal(.6043360290418436, w.S.MonitorT, 11);
        // Meep reads the minus-flux fields back from a single precision file.
        Assert.InRange(Math.Abs(.17267596985646766 - w.P.MonitorR), 0, 1e-8);
        Assert.InRange(Math.Abs(.09433389038993646 - w.S.MonitorR), 0, 1e-8);
    }
}
