using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoFiniteTests
{
    private static NanoScene Example => MicroOpticsExamples.FiniteDipole().Scene;

    private static NanoScene Scene(string id)
    {
        var m = Example;
        var d = m.Finite!;
        return id switch
        {
            "grid" => m,
            "array" => m with
            {
                Structures = [m.Structures[0] with { Radius = 26, PitchX = 74, PitchY = 70, CountX = 2, CountY = 2 }],
                BaseX = 138, Finite = d with { Dipole = d.Dipole with { Axis = NanoFieldComponent.Ez } }
            },
            "air" => m with
            {
                Structures = [], BaseX = 138, Pml = new(80),
                Finite = d with { IncludeSubstrate = false, Dipole = d.Dipole with { Axis = NanoFieldComponent.Ex } }
            },
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
    }

    [Theory]
    [InlineData("air", 0, NanoFieldComponent.Ex)]
    [InlineData("array", 4, NanoFieldComponent.Ez)]
    [InlineData("grid", 9, NanoFieldComponent.Ey)]
    [InlineData("air", 0, NanoFieldComponent.Hx)]
    [InlineData("array", 4, NanoFieldComponent.Hz)]
    [InlineData("grid", 9, NanoFieldComponent.Hy)]
    public void ReproducesNativeMeepOnFacesEdgesAndCorners(string name, int count, NanoFieldComponent axis)
    {
        var m = Scene(name);
        var domain = m.Finite!;
        m = m with { Finite = domain with { Dipole = domain.Dipole with { Axis = axis } } };
        var plan = NanoFiniteSolver.Plan(m);
        Assert.Equal((20, 18, 22), (plan.Nx, plan.Ny, plan.Nz));
        Assert.Equal(7920, plan.Cells);
        Assert.Equal(count, plan.ObjectCount);
        Assert.Equal(.4, plan.Courant, 12);
        Assert.Equal(plan.Mesh, NanoSpectrumSolver.PlanMesh(m));
        var folder = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "validation", "rechecks", "2026-12-30", axis >= NanoFieldComponent.Hx ? "meep-sources" : "meep-finite");
        IEnumerable<string[]> Rows(string file) => File.ReadLines(Path.Combine(folder, file)).Skip(1)
            .Select(line => line.Split(',')).Where(row => row[0] == name);
        double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);
        var native = Rows("probes.csv").ToLookup(row => int.Parse(row[1], CultureInfo.InvariantCulture));
        int checkedValues = 0;
        var field = NanoFdtd.RunFinite(m, null, default, null, (step, read) =>
        {
            foreach (var row in native[step])
            foreach (var component in Enum.GetValues<NanoFieldComponent>())
            {
                double value = read(component, 1000 * Number(row[2]), 1000 * Number(row[3]), 1000 * Number(row[4]));
                Assert.InRange(Math.Abs(value - Number(row[(int)component + 5])), 0, 2e-12);
                checkedValues++;
            }
        });
        Assert.Equal(264, checkedValues);
        Assert.True(field.IsFrequencyDomain);
        Assert.Equal(m.Finite!.Dipole.Axis, field.DipoleAxis);
        Assert.Equal((13, 11), (field.Width, field.Height));
        Assert.Equal(3973, field.Step);
        var f = Assert.Single(Rows("phasors.csv"));
        Assert.Equal(Number(f[1]), field.Step);
        var hy = field.Values[7 * field.Width + 8];
        Assert.InRange(Complex.Abs(hy - new Complex(Number(f[2]), Number(f[3]))), 0, 1e-13);
        var trace = Assert.IsType<NanoTimeTrace>(field.Trace);
        Assert.Equal(field.Step + 1, trace.Samples.Count);
        Assert.All(trace.Samples, z => Assert.Equal(0, z.Imaginary));
        Assert.Equal(.5, trace.Shift);
        foreach (var group in native)
        {
            var row = group.Single(r => r[2] == "0.04" && r[3] == "0.04" && r[4] == "0.02");
            Assert.InRange(Math.Abs(trace.Samples[group.Key].Real - Number(row[9])), 0, 2e-12);
        }
    }

    [Fact]
    public void PhysicalArrayDoesNotWrapAndLastSolidTakesPrecedence()
    {
        var scene = Example;
        var layer = scene.Structures[0] with
        {
            X = 54, Y = -53, CountX = 1, CountY = 1, Radius = 10, Material = NanoMaterial.Titania
        };
        var geo = new NanoYeeGeometry(scene.WithStructures([scene.Structures[0], layer]), 1);
        Assert.Equal(NanoMaterial.Titania, geo.Point(54, -53, 20));
        Assert.Equal(NanoMaterial.Silica, geo.Point(-54, -53, 20));
        Assert.Equal(NanoMaterial.Silica, geo.Point(54, -53, -20));
        Assert.Null(geo.Point(108, -53, 20));
        Assert.Null(geo.Point(108, -53, -20));
        Assert.Null(new NanoYeeGeometry(Scene("air"), 1).Point(0, 0, -20));
    }

    [Fact]
    public void RejectsIncompatibleModesAndPayloadsBeforeAllocating()
    {
        var s = Example;
        var d = s.Finite!;
        var m = s.FieldMonitor!;
        Assert.Throws<InvalidDataException>(() => NanoSpectrumSolver.Calculate(s));
        Assert.Throws<InvalidDataException>(() => NanoFiniteSolver.Plan(NanoScene.Example));
        foreach (var invalid in new[]
        {
            s with { Solver = NanoSolver.Rcwa }, s with { AutoMesh = true }, s with { CheckMesh = true },
            s with { IncidenceDegrees = 10 }, s with { Finite = d with { Radiation =
                new(NanoFieldPlane.Oblique, 0, 0, 0, 20, 20, 600, 0, 0, 1000) } },
            s with { FieldMonitor = null }, s with { FieldMonitor = m with { IsS = true } },
            s with { FieldMonitor = m with { OffsetNm = 141 } },
            s with { FieldMonitor = m with { Probe = new(0, -101, 0) } },
            s with { Finite = d with { SizeXNm = 1e9, SizeYNm = 1e9 } },
            s with { Finite = d with { Dipole = d.Dipole with { XNm = 101 } } },
            s with { Finite = d with { Dipole = d.Dipole with { Axis = (NanoFieldComponent)6 } } },
            s with { Finite = d with { Dipole = d.Dipole with { Axis = NanoFieldComponent.Hx, ZNm = 121 } } },
            s with { Pml = new(19) }, s with { BaseX = 241 },
            s with { Structures = [s.Structures[0] with { CountY = 7 }] }
        }) Assert.Throws<InvalidDataException>(() => NanoFiniteSolver.Plan(invalid));
        var rounded = s with { Finite = d with { SizeXNm = 401 } };
        Assert.Equal(22, NanoFiniteSolver.Plan(rounded).Nx);
        Assert.Equal(220, rounded.Finite.HalfExtents(s.MeshStep, s.Pml).X);
    }

    [Fact]
    public async Task FiniteVersionAndDipoleRoundTripAndCannotBeDowngraded()
    {
        string path = Path.GetTempFileName();
        try
        {
            var m = Example;
            await NanoSceneFile.SaveAsync(path, m);
            var text = await File.ReadAllTextAsync(path);
            Assert.Contains("micro-optics-scene-v11", text);
            var loaded = await NanoSceneFile.LoadAsync(path);
            Assert.Equal(m.Structures, loaded.Structures);
            Assert.Equal(m, loaded with { Structures = m.Structures });
            await File.WriteAllTextAsync(path, text.Replace("scene-v11", "scene-v10"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(path));
            var d = m.Finite!;
            var magnetic = m with { Finite = d with { Dipole = d.Dipole with { Axis = NanoFieldComponent.Hx } } };
            await NanoSceneFile.SaveAsync(path, magnetic);
            text = await File.ReadAllTextAsync(path);
            Assert.Contains("micro-optics-scene-v12", text);
            Assert.DoesNotContain("IsMagnetic", text);
            Assert.Equal(magnetic.Finite, (await NanoSceneFile.LoadAsync(path)).Finite);
            await File.WriteAllTextAsync(path, text.Replace("scene-v12", "scene-v11"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(NanoFieldComponent.Ex)]
    [InlineData(NanoFieldComponent.Hz)]
    public async Task ExportsOnlyRecordedTotalFieldAndTraceWithDipoleAxis(NanoFieldComponent axis)
    {
        var m = Scene("air");
        var d = m.Finite!;
        m = m with { Finite = d with { Dipole = d.Dipole with { Axis = axis } } };
        var monitor = m.FieldMonitor! with { Plane = NanoFieldPlane.YZ, OffsetNm = 40, Component = NanoFieldComponent.Ex };
        var field = NanoFiniteSolver.Calculate(m with { FieldMonitor = monitor });
        Assert.Equal((11, 15), (field.Width, field.Height));
        Assert.False(NanoFdtdCsv.Available(NanoFdtdTable.Trace, field with { Trace = null }));
        Assert.False(NanoFdtdCsv.Available(NanoFdtdTable.Field, field with { IsFrequencyDomain = false }));
        string path = Path.GetTempFileName();
        try
        {
            foreach (var table in Enum.GetValues<NanoFdtdTable>())
            {
                bool valid = table is NanoFdtdTable.Field or NanoFdtdTable.Trace;
                Assert.Equal(valid, NanoFdtdCsv.Available(table, field));
                if (!valid) continue;
                await NanoFdtdCsv.ExportAsync(path, table, field);
                var lines = await File.ReadAllLinesAsync(path);
                Assert.Equal(1 + (table == NanoFdtdTable.Field ? field.Values.Count : field.Trace!.Samples.Count), lines.Length);
                Assert.StartsWith("wavelength_nm,component,dipole_axis,", lines[0]);
                Assert.DoesNotContain("power_check", lines[0]);
                Assert.All(lines.Skip(1), l =>
                {
                    Assert.StartsWith($"600,Ex,{axis},", l);
                    Assert.Equal(lines[0].Split(',').Length, l.Split(',').Length);
                });
                if (table == NanoFdtdTable.Field) Assert.StartsWith($"600,Ex,{axis},YZ,40,-100,-140,", lines[1]);
            }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void StopDoesNotReturnAnIncompleteField()
    {
        using var cts = new CancellationTokenSource();
        int last = 0;
        Assert.Throws<OperationCanceledException>(() => NanoFdtd.RunFinite(Example, null, cts.Token, null, (i, _) =>
        {
            last = i;
            if (i == 12) cts.Cancel();
        }));
        Assert.Equal(12, last);
    }
}
