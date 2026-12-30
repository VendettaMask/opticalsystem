using System.Numerics;
using System.Runtime.Intrinsics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoMeepTimeTests
{
    [Fact]
    public void UnaveragedNormalPulseUsesTheArchivedSchemeContactCoordinates()
    {
        var cell = new NanoUnitCell(NanoScene.Example with { Solver = NanoSolver.Fdtd });
        var grid = NanoFdtd.Plan(cell);
        Assert.Equal(10, grid.Mesh.Step);
        var geometry = NanoYeeGeometry.ForPulse(cell, grid);
        // Compare the cap and radial contacts against the generated Scheme
        // cylinder at -0.014999999 um above the -0.464999999 um substrate.
        Assert.Equal(NanoMaterial.Titania, geometry.Point(9.5, 0, 60));
        Assert.Equal(NanoMaterial.Titania, geometry.Point(-9.5, 0, .5));
        Assert.Null(geometry.Point(9.5, 0, 60.5));
        Assert.Equal(NanoMaterial.Silica, geometry.Point(0, 0, 0));
        Assert.Null(geometry.Point(0, 0, -30));
    }

    [Fact]
    public void PmlUsesDistinctHalfCellCoordinatesAtBothBoundaries()
    {
        var e = NanoMeepPml.Layers(17, 4, 20, 8, false);
        var h = NanoMeepPml.Layers(17, 4, 20, 8, true);
        double wall = -Math.Log(1e-15) * 3 * 8 / (8 * 80);
        Assert.Equal(wall, e[0].Sigma, 14);
        Assert.Equal(wall * .875 * .875, h[0].Sigma, 14);
        Assert.Equal(wall / 4, e[2].Sigma, 14);
        Assert.Equal(e[2].Sigma, h[2].SigmaW);
        Assert.Equal(e[2].SigmaW, h[2].Sigma);
        Assert.False(e[4].Active);
        Assert.False(h[11].Active);
        Assert.Equal(0, e[12].Sigma);
        Assert.True(e[12].Active);
        for (int k = 0; k < 4; k++)
        {
            Assert.Equal(h[k].Sigma, h[15 - k].Sigma);
            if (k > 0) Assert.Equal(e[k].Sigma, e[16 - k].Sigma);
        }
    }

    [Fact]
    public void ZOnlyPmlUpdatesTangentialFluxAndLongitudinalWOnBothComplexLanes()
    {
        var layer = new NanoMeepPml(.25, .125);
        double x = 0, y = 0, z = 0, fu = 0, fw = 0;
        layer.Update(ref x, ref y, ref z, ref fu, ref fw, 5, 10, 8);
        Assert.Equal((4d, 8d, 9d, 5d, 8d), (x, y, z, fu, fw));
        layer.Update(ref x, ref y, ref z, ref fu, ref fw, 2, -1, -4);
        Assert.Equal((4d, 4d, 6.5, 7d, 4d), (x, y, z, fu, fw));

        var signs = Vector256.Create(1d, -1d, 2d, -2d);
        var a = signs * 4;
        var b = signs * 8;
        var c = signs * 9;
        var u = signs * 5;
        var w = signs * 8;
        layer.Update(ref a, ref b, ref c, ref u, ref w, signs * 2, -signs, signs * -4);
        Assert.Equal(signs * x, a);
        Assert.Equal(signs * y, b);
        Assert.Equal(signs * z, c);
        Assert.Equal(signs * fu, u);
        Assert.Equal(signs * fw, w);
    }

    [Fact]
    public void GaussianUsesTheHalfStepDerivativeAndDeltaSheetWeight()
    {
        var source = new NanoMeepGaussian(2 * Math.PI / 1000, 500);
        Assert.Equal(Complex.Zero, source.Dipole(-.01));
        Assert.Equal(Complex.Zero, source.Dipole(6.01));
        Assert.NotEqual(Complex.Zero, source.Dipole(6));
        Assert.Equal(1 / (2 * Math.PI), source.Dipole(3).Imaginary, 14);
        // t+dt/2 and t+3dt/2 straddle the peak by 1/16 um/c.
        Complex increment = source.SheetIncrement(23, 125, 250);
        Assert.Equal(-4 * Math.Exp(-1d / 128) * Math.Sin(Math.PI / 8) / Math.PI, increment.Real, 14);
        Assert.Equal(0, increment.Imaginary, 14);
        Assert.Equal(increment * 2, source.SheetIncrement(23, 125, 125));
    }

    [Theory]
    [InlineData(20, 1070, 855, 128, 25, 35, 101, 9860)]
    [InlineData(10, 1075, 847.5, 209, 28, 50, 177, 16662)]
    public void AlignedFixedAngleCellsUseTheOriginalSourceAndBothFluxPlanes(
        double step, double sourceZ, double frontZ, int nz, int source, int front, int back, int steps)
    {
        var cell = new NanoUnitCell(NanoScene.Example with
        {
            Structures = [], Solver = NanoSolver.Fdtd, AutoMesh = false, MeshStep = step,
            TimeWindowFs = 200, IncidenceDegrees = 45, AzimuthDegrees = 37,
            SourceZ = sourceZ, MonitorZ = frontZ
        });
        var g = NanoFdtd.Plan(cell);
        Assert.Equal((nz, source, front, back, steps), (g.Nz, g.Source, g.Front, g.Back, g.Mesh.Steps));
        Assert.Equal((0d, .75, .75), (g.SourceFraction, g.FrontFraction, g.BackFraction));
        Assert.Equal(1600, g.PulseWidthNm);
        Assert.Equal((int)Math.Ceiling(35200 / g.Dt), g.AirSteps);
    }

    [Fact]
    public void SourceWidthIncludesTheWholeGaussianAndTheRequestedTimeAfterwards()
    {
        var scene = NanoScene.Example with
        {
            Structures = [], Solver = NanoSolver.Fdtd, IncidenceDegrees = 80, AzimuthDegrees = 145,
            MeshStep = 10, TimeWindowFs = 100, GaussianWidthFs = 15
        };
        var cell = new NanoUnitCell(scene);
        var grid = NanoFdtd.Plan(cell);
        Assert.Equal(15, grid.Mesh.GaussianWidthFs);
        Assert.Equal(17804, grid.AirSteps);
        Assert.Equal(17804, grid.Mesh.Steps);
        var sample = NanoFdtd.ScanBloch(cell, grid, null, [600], null, default).Single();
        // 13-pulse-p/s.ctl. Matching the native result does not imply convergence.
        Assert.False(sample.Resolved);
        Assert.Equal(1.0935366962540707, sample.BlochReview!.P.MonitorT, 12);
        Assert.Equal(.06106108261491267, sample.BlochReview.P.MonitorR, 12);
        Assert.Equal(.8947544967143933, sample.BlochReview.S.MonitorT, 12);
        Assert.Equal(.28798168862014667, sample.BlochReview.S.MonitorR, 12);
        foreach (double w in new[] { 0, -1, .0001, 5000, double.PositiveInfinity, double.NaN })
            Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.PlanMesh(scene with { GaussianWidthFs = w }));
    }

    [Theory]
    [InlineData(false, 2, 7885, .01582022173908, .057009203858800914)]
    [InlineData(true, 3, 10193, .017824896030006712, .09944981616514832)]
    public void BothNormalSourcePathsMatchRunSourcesPlus(bool bloch, double width, int steps, double re, double im)
    {
        var scene = NanoScene.Example with
        {
            Structures = [new("Ridge", NanoShape.Box, NanoMaterial.Silica, 10, 20, 20, 60, 40, 20, 1, 1, 0, 0, 30)],
            Solver = NanoSolver.Fdtd, MeshStep = 10, AutoMesh = false, SourceZ = bloch ? 1080 : 1075, MonitorZ = 845,
            TimeWindowFs = 100, Margin = bloch ? 130 : 120, Pml = bloch ? null : new(320, 1e-12, 2),
            GaussianWidthFs = width, BlochBand = bloch ? new(600, 600, false) : null,
            FieldMonitor = new(NanoFieldPlane.XY, 30, NanoFieldComponent.Ex, 600)
        };
        var observed = scene with { FieldMonitor = scene.FieldMonitor! with { Probe = new(0, 0, 30) } };
        var f = NanoSpectrumSolver.Calculate(observed).Single(p => p.Field != null).Field!;
        Assert.Contains(f.Trace!.Samples, z => z.Real != 0);
        Assert.All(f.Trace.Samples, z => Assert.Equal(0, z.Imaginary));
        Assert.Equal(steps, f.Step);
        Assert.InRange((f.Values[6] - new Complex(re, im)).Magnitude, 0, 1e-12);
    }

    [Fact]
    public async Task CustomWidthIsVersionedIndependentlyOfTheMonitor()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var scene = NanoScene.Example with { GaussianWidthFs = 2.5 };
            await NanoSceneFile.SaveAsync(path, scene);
            var text = await File.ReadAllTextAsync(path);
            Assert.Contains("micro-optics-scene-v10", text);
            Assert.Equal(2.5, (await NanoSceneFile.LoadAsync(path)).GaussianWidthFs);
            await File.WriteAllTextAsync(path, text.Replace("scene-v10", "scene-v9"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void FixedAngleDispersionMatchesBothPolarizationsOfTheArchivedPlate()
    {
        var cell = new NanoUnitCell(NanoScene.Example with
        {
            Structures = [], Solver = NanoSolver.Fdtd, AutoMesh = false, MeshStep = 20,
            TimeWindowFs = 200, IncidenceDegrees = 45, AzimuthDegrees = 37,
            SourceZ = 1070, MonitorZ = 855
        });
        var (fine, coarse) = NanoFdtd.PlanPair(cell);
        var samples = NanoFdtd.ScanBloch(cell, fine, coarse, [550, 600, 650], null, default);
        Assert.Equal(new[] { 550d, 600, 650 }, samples.Select(s => s.Wavelength));
        var result = samples[1].BlochReview!;
        // 733498ea:inputs/plate-a45-f37-d20-{p,s}.ctl. T is in memory,
        // while the upstream minus-flux file used single-precision fields.
        Assert.Equal(.9818554832324408, result.P.MonitorT, 12);
        Assert.Equal(.8097992467696165, result.S.MonitorT, 12);
        Assert.InRange(Math.Abs(result.P.MonitorR - .0181298125791430), 0, 1e-8);
        Assert.InRange(Math.Abs(result.S.MonitorR - .1901823465269802), 0, 1e-8);
        Assert.Equal(9860, result.P.Steps);
        Assert.Equal(9860, result.S.Steps);
    }

    private sealed class Interrupt(CancellationTokenSource stop) : IProgress<NanoProgress>
    {
        public void Report(NanoProgress value)
        {
            if (value.Completed > 0) stop.Cancel();
        }
    }

    [Fact]
    public void CancellingAFixedAngleSweepAfterWorkStartsReturnsNoPartialSpectrum()
    {
        using var stop = new CancellationTokenSource();
        var scene = NanoScene.Example with
        {
            Structures = [], Solver = NanoSolver.Fdtd, MeshStep = 20,
            TimeWindowFs = 100, IncidenceDegrees = 30, AzimuthDegrees = 90
        };
        Assert.ThrowsAny<OperationCanceledException>(() => NanoSpectrumSolver.Calculate(scene,
            NanoSolver.Fdtd, progress: new Interrupt(stop), cancellation: stop.Token));
    }
}
