using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoAdvancedTests
{
    private static NanoScene Example => MicroOpticsExamples.FiniteRadiation().Scene;
    private static double[] Original(string key, int occurrence = 0) =>
        File.ReadLines(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation", "rechecks", "2026-12-30", "meep-advanced", "native.csv"))
            .Where(line => line.StartsWith(key + ",", StringComparison.Ordinal)).Skip(occurrence).First()
            .Split(',').Skip(1).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();

    private static void Compare(double[] expected, double[] actual, params double[] tolerance)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < actual.Length; i++)
            Assert.InRange(Math.Abs(expected[i] - actual[i]), 0, tolerance.Length == 1 ? tolerance[0] : tolerance[i]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaysNativeSurfaceAndRestoresResult(bool nonlinear)
    {
        var scene = Example;
        string prefix = nonlinear ? "n" : "";
        Assert.True(scene.SubpixelInterfaces);
        if (nonlinear)
            scene = scene with
            {
                Finite = scene.Finite! with
                {
                    Radiation = new(NanoFieldPlane.XZ, 3, 77, -4, 95, 90, 600, 250, 1350, -123),
                    Nonlinearity = new(NanoMaterial.Silica, 2e-5, 7e-9, 1e-5, 4e-9)
                }
            };
        var data = NanoFiniteSolver.Calculate(scene);
        Assert.Equal(Original(prefix + "steps")[0], (double)data.Step);
        var file = Path.GetTempFileName();
        try
        {
            await NanoSceneFile.SaveProjectAsync(file, new(scene, [], data));
            string json = await File.ReadAllTextAsync(file);
            Assert.Contains("micro-optics-scene-v15", json);
            var loaded = await NanoSceneFile.LoadProjectAsync(file);
            Assert.Equal(scene.Finite!.Nonlinearity, loaded.Scene.Finite!.Nonlinearity);
            var r = Assert.IsType<NanoRadiationResult>(loaded.FiniteField!.Radiation);
            Assert.Equal(scene.Finite.Radiation, r.Monitor);
            Compare(Original(prefix + "surface"), [r.Flux, r.ForceX, r.ForceY, r.ForceZ], 1e-12);
            Compare(Original(prefix + "density"), [r.Ldos!.Value, r.F.Real, r.F.Imaginary, r.J.Real, r.J.Imaginary],
                2e-10, 1e-6, 1e-6, 1e-12, 1e-12);
            Compare(Original(prefix + "radiation"), r.FarField.SelectMany(z => new[] { z.Real, z.Imaginary }).ToArray(), 1e-12);
            await File.WriteAllTextAsync(file, json.Replace("micro-optics-scene-v15", "micro-optics-scene-v14"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadProjectAsync(file));
            await NanoFdtdCsv.ExportAsync(file, NanoFdtdTable.Diagnostics, data);
            var rows = await File.ReadAllLinesAsync(file);
            Assert.Equal(2, rows.Length);
            Assert.Contains("LDOS,Ex_re,Ex_im", rows[0]);
            Assert.Equal(rows[0].Split(',').Length, rows[1].Split(',').Length);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void TwoDampedModesMatchOriginalHarminv()
    {
        var signal = Enumerable.Range(0, 4000).Select(i =>
            .7 * Complex.Exp(new Complex(-.031, -2 * Math.PI * 1.63) * (i * .008)) +
            new Complex(.24, -.03) * Complex.Exp(new Complex(-.062, -2 * Math.PI * 1.78) * (i * .008))).ToArray();
        var modes = NanoHarminv.Analyze(signal, .008, 1.5, 1.9);
        Assert.Equal(2, modes.Length);
        for (int i = 0; i < modes.Length; i++)
        {
            var m = modes[i];
            Compare(Original("mode", i), [m.Frequency, m.ImaginaryFrequency, m.Q, m.Amplitude.Real,
                m.Amplitude.Imaginary, m.Error], 1e-11, 1e-11, 1e-7, 1e-10, 1e-10, 1e-11);
        }
        Assert.Empty(NanoHarminv.Analyze(new Complex[10], .008, 1.5, 1.9));
        Assert.Throws<InvalidDataException>(() => NanoHarminv.Analyze(signal[..5], .008, 1.5, 1.9));
        Assert.Throws<OperationCanceledException>(() => NanoHarminv.Analyze(signal, .008, 1.5, 1.9, token: new(true)));
    }

    [Fact]
    public void ParallelYeeSlabsPreserveEveryFieldSample()
    {
        var scene = Example;
        var one = NanoFiniteSolver.Calculate(scene, threadCount: 1);
        var three = NanoFiniteSolver.Calculate(scene with { Finite = scene.Finite! with { Threads = 3 } });
        Assert.Equal(one.Values.ToArray(), three.Values.ToArray());
        Assert.Equal(one.Trace!.Samples.ToArray(), three.Trace!.Samples.ToArray());
        Assert.Equal(one.Radiation!.FarField, three.Radiation!.FarField);
        Assert.Equal(one.Radiation.ForceZ, three.Radiation.ForceZ);
        Assert.Throws<ArgumentOutOfRangeException>(() => NanoFiniteSolver.Calculate(scene, threadCount: 0));
    }

    [Fact]
    public async Task ZerothOrderSourceAndDecompositionMatchMpb()
    {
        var s = MicroOpticsExamples.FiniteModes().Scene;
        var data = NanoFiniteSolver.Calculate(s);
        var r = data.Radiation!;
        Assert.Equal(Original("msteps")[0], (double)data.Step);
        Compare(Original("msurface"), [r.Flux, r.ForceX, r.ForceY, r.ForceZ], 1e-12);
        Compare(Original("mradiation"), r.FarField.SelectMany(z => new[] { z.Real, z.Imaginary }).ToArray(), 1e-12);
        Assert.Null(r.Ldos);
        Assert.Equal(2, r.Modes!.Length);
        foreach (var a in r.Modes)
            Compare(Original("coefficient", (int)a.Polarization), [a.Forward.Real, a.Forward.Imaginary,
                a.Backward.Real, a.Backward.Imaginary, a.GroupVelocity], 1e-10);
        string path = Path.GetTempFileName();
        try
        {
            await NanoSceneFile.SaveProjectAsync(path, new(s, [], data));
            var project = await NanoSceneFile.LoadProjectAsync(path);
            Assert.Equal(r.Modes, project.FiniteField!.Radiation!.Modes);
            await NanoFdtdCsv.ExportAsync(path, NanoFdtdTable.Diagnostics, data);
            var rows = File.ReadAllLines(path);
            Assert.Contains("Ex_plus_re", rows[0]);
            Assert.Equal(rows[0].Split(',').Length, rows[1].Split(',').Length);
        }
        finally { File.Delete(path); }
        var d = s.Finite!;
        Assert.Throws<InvalidDataException>(() => (s with { Finite = d with
            { Dipole = d.Dipole with { Axis = NanoFieldComponent.Ez } } }).Validate());
    }

    [Fact]
    public async Task SolvesComplexContinuousWaveAgainstNativeFields()
    {
        var s = MicroOpticsExamples.FiniteCw().Scene;
        var d = s.Finite!;
        var data = NanoFiniteSolver.Calculate(s);
        Assert.InRange(data.ContinuousWave!.RelativeResidual, 0, 1e-10);
        Assert.Equal(6, data.AllFields().Count());
        foreach (var map in data.AllFields())
        {
            Assert.False(map.Dielectric!.UsesLorentzPoles);
            Compare(Original("cw", (int)map.Monitor.Component), new[] { (1, 3), (3, 3), (4, 2) }
                .Select(p => map.Values[p.Item1 + p.Item2 * map.Width])
                .SelectMany(z => new[] { z.Real, z.Imaginary }).ToArray(), 1e-7);
        }
        string path = Path.GetTempFileName();
        try
        {
            await NanoSceneFile.SaveProjectAsync(path, new(s, [], data));
            var project = await NanoSceneFile.LoadProjectAsync(path);
            Assert.Equal(data.ContinuousWave, project.FiniteField!.ContinuousWave);
            await NanoFdtdCsv.ExportAsync(path, NanoFdtdTable.Field, data);
            Assert.Contains("iterations,relative_residual,cw_real,cw_imag", File.ReadLines(path).First());
        }
        finally { File.Delete(path); }
        Assert.Throws<ArithmeticException>(() => NanoFiniteSolver.Calculate(s with
            { Finite = d with { SolveCw = d.SolveCw! with { MaximumIterations = 1 } } }));
        Assert.Throws<InvalidDataException>(() => (s with { Finite = d with { Source = null } }).Validate());
    }

    [Fact]
    public void RejectsInvalidMaterialApertureAndGeometry()
    {
        var s = Example;
        var d = s.Finite!;
        var plane = d.Radiation!;
        foreach (var input in new[] { plane with { Z = 70 }, plane with { TargetZ = 68 },
            plane with { Width = 500 }, plane with { X = -32, Y = 5, Z = 9 }, plane with { Height = double.NaN } })
            Assert.Throws<InvalidDataException>(() => NanoFiniteSolver.Plan(s with { Finite = d with { Radiation = input } }));
        Assert.Throws<InvalidDataException>(() => NanoFiniteSolver.Plan(s with
            { Finite = d with { Nonlinearity = new(NanoMaterial.Silica, double.NaN, 0, 0, 0) } }));
        Assert.Throws<InvalidDataException>(() => (s with { Structures = [s.Structures[0] with { TopRadius = -1 }] }).Validate());
        Assert.Throws<InvalidDataException>(() => (s with { Structures = [s.Structures[1] with { WedgeDegrees = 0 }] }).Validate());
    }
}
