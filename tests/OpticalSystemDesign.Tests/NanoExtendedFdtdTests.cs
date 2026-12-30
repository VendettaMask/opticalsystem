using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoExtendedFdtdTests
{
    private static NanoScene Device => MicroOpticsExamples.FiniteBoolean().Scene;
    private static string Reference(string name) => Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
        "validation", "rechecks", "2026-12-30", "meep-extended", name);

    private static NanoScene Input(int model, int resolution)
    {
        var m = Device;
        return m with
        {
            MeshStep = 1000d / resolution,
            Structures = model == 0 ? m.Structures : [],
            Finite = m.Finite! with
            {
                VerifyMesh = false,
                Dipole = m.Finite.Dipole with { Axis = model == 0 ? NanoFieldComponent.Ex : NanoFieldComponent.Hy },
                Source = model switch
                {
                    0 => m.Finite.Source, 1 => new(33, 0, 0, 1.25, 8, .2), _ => new(67, 25, 15, 1.25)
                }
            }
        };
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(1, 50)]
    [InlineData(2, 50)]
    [InlineData(0, 100)]
    public void UniformSourcesMatchOriginalMeepOnTheTiltedPlane(int model, int resolution)
    {
        static double Value(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        string[][] Rows(string file) => File.ReadLines(Reference(file)).Skip(1)
            .Select(l => l.Split(',')).Where(r => Value(r[0]) == model && Value(r[1]) == resolution).ToArray();
        var data = Rows("device-native.csv");
        Assert.Equal(25, data.Length);
        var snapshots = Rows("device-samples.csv").ToLookup(r => (int)Value(r[2]));
        int count = 0;
        var field = NanoFdtd.RunFinite(Input(model, resolution), null, default, null, (step, read) =>
        {
            foreach (var row in snapshots[step])
            {
                var point = data[(int)Value(row[3])];
                foreach (var c in Enum.GetValues<NanoFieldComponent>())
                {
                    double At(int i) => Value(point[i]) * 1000;
                    var delta = read(c, At(4), At(5), At(6)) - Value(row[(int)c + 4]);
                    Assert.InRange(Math.Abs(delta), 0, 2e-12);
                    count++;
                }
            }
        });
        Assert.Equal(600, count);
        Assert.Null(field.FieldMesh);
        foreach (var row in data)
        {
            int u = (int)Value(row[3]) % 5, v = (int)Value(row[3]) / 5;
            Assert.Equal((int)Value(row[2]), field.Step);
            var expected = new Complex(Value(row[7]), Value(row[8]));
            // The ten nm map has an extra row between reference points. Its
            // U spacing is ten nm, so only the end/centre columns coincide.
            if (resolution == 100 && u % 2 != 0) continue;
            int index = resolution == 100 ? v * 2 * field.Width + u * 3 / 2 : v * field.Width + u;
            Assert.InRange((field.Values[index] - expected).Magnitude, 0, 1e-13);
        }
    }

    [Fact]
    public async Task PairReportsTheUnresolvedDeviceAndExportsBothFieldsAtIdenticalCoordinates()
    {
        var plan = NanoFiniteSolver.Plan(Device);
        Assert.Equal(20, plan.Mesh.Step);
        Assert.Equal(10, plan.Refinement!.Mesh.Step);
        Assert.Equal(plan.Mesh.PmlThicknessNm, plan.Refinement.Mesh.PmlThicknessNm);
        Assert.Equal(plan.Cells * 8, plan.Refinement.Cells);
        var result = NanoFiniteSolver.Calculate(Device);
        var review = Assert.IsType<NanoFieldMeshReview>(result.FieldMesh);
        Assert.False(review.Passed);
        Assert.Equal(.16730645408053116, review.RelativeDifference!.Value, 11);
        Assert.Equal((5,5,7945), (result.Width,result.Height,result.Step));
        Assert.Equal(7946, result.Trace!.Samples.Count);
        Assert.Equal(25, review.CoarseValues.Count);
        var expected = File.ReadLines(Reference("device-native.csv")).Skip(1).Where(x => x.StartsWith("0,"))
            .Select(line => line.Split(',')).ToArray();
        Assert.Equal(50, expected.Length);
        var file = Path.GetTempFileName();
        try
        {
            await NanoFdtdCsv.ExportAsync(file, NanoFdtdTable.Field, result);
            var lines = File.ReadAllLines(file);
            Assert.Equal(26, lines.Length);
            Assert.EndsWith("relative_difference,field_mesh_passed", lines[0]);
            static double Number(string s) => double.Parse(s, CultureInfo.InvariantCulture);
            for (int j = 0; j < 25; j++)
            {
                var cols = lines[j + 1].Split(',');
                Assert.Equal(lines[0].Split(',').Length, cols.Length);
                Assert.Equal("False", cols[^1]);
                Assert.Equal("gaussian", cols[17]);
                for (int i = 0; i < 3; i++)
                    Assert.Equal(Number(expected[j][4+i]) * 1000, Number(cols[4+i]), 11);
                Complex Read(string[] row, int k) => new(Number(row[k]), Number(row[k+1]));
                Assert.InRange((Read(cols,9) - Read(expected[j+25],7)).Magnitude, 0, 1e-13);
                Assert.InRange((Read(cols,22) - Read(expected[j],7)).Magnitude, 0, 1e-13);
            }
        }
        finally { File.Delete(file); }
    }

    private sealed class ProgressSink(Action<NanoProgress> action) : IProgress<NanoProgress>
    {
        public void Report(NanoProgress progress) => action(progress);
    }

    [Fact]
    public void CancellingOnTheSecondMeshStopsThePairAndKeepsTheRoundedBox()
    {
        var scene = Device with { Finite = Device.Finite! with { SizeXNm = 219, SizeYNm = 233, SizeZNm = 239 } };
        var plan = NanoFiniteSolver.Plan(scene);
        var fine = plan.Refinement!;
        Assert.Equal((plan.HalfX, plan.HalfY, plan.HalfZ), (fine.HalfX, fine.HalfY, fine.HalfZ));
        using var cts = new CancellationTokenSource();
        int last = -1;
        var progress = new ProgressSink(p =>
        {
            Assert.Equal(plan.Mesh.Steps + fine.Mesh.Steps, p.Total);
            Assert.InRange(p.Completed, last, p.Total);
            last = p.Completed;
            if (last > plan.Mesh.Steps) cts.Cancel();
        });
        Assert.Throws<OperationCanceledException>(() => NanoFiniteSolver.Calculate(scene, progress, cts.Token));
        Assert.InRange(last, plan.Mesh.Steps + 1, plan.Mesh.Steps + fine.Mesh.Steps - 1);
    }

    [Fact]
    public void FieldMeshComparisonUsesTheMeepInfinityNormAndZeroCase()
    {
        var monitor = Device.FieldMonitor!;
        NanoFieldSlice Map(double x, double y) => new(monitor, 2, 1, 0, 0, 1, 1, 1, 1, true,
            new Complex[] { x, new(0, y) });
        Assert.True(NanoFieldMeshReview.Compare(20, Map(100,0), Map(100,1)).Passed);
        Assert.False(NanoFieldMeshReview.Compare(20, Map(100,0), Map(100,1.01)).Passed);
        var zero = NanoFieldMeshReview.Compare(20, Map(0,0), Map(0,0));
        Assert.True(zero.Passed);
        Assert.Null(zero.RelativeDifference);
    }

    [Fact]
    public void FiniteBooleanMaterialSelectionHandlesWholeArraysAndRevealsAir()
    {
        var item = Device.Structures[0];
        var subtract = Device.Structures[1] with { X = 0, Y = -15, CountX = 2, PitchX = 40 };
        var scene = Device with { Structures = [item,subtract] };
        var g = new NanoYeeGeometry(scene, 1);
        Assert.Null(g.Point(-20, -15, 0));
        Assert.Null(g.Point(20, -15, 0));
        Assert.Equal(NanoMaterial.Silica, g.Point(0, -15, 0));
        Assert.Null(g.Point(11, 20, 0));
        Assert.Equal(NanoMaterial.Silica, g.Point(-53, -37, 0));
        var mask = new NanoYeeGeometry(Device, 1);
        Assert.Null(mask.Point(-50, -35, 0));
        var union = new NanoYeeGeometry(scene with { Structures = [item,subtract,item with { Material = NanoMaterial.Titania }] }, 1);
        Assert.Equal(NanoMaterial.Titania, union.Point(20, -15, 0));
    }

    [Fact]
    public async Task VersionThirteenRoundTripsAndRejectsDowngrades()
    {
        var file = Path.GetTempFileName();
        try
        {
            foreach (var scene in new[] { Device, Input(1,50), Input(2,50) })
            {
                await NanoSceneFile.SaveAsync(file, scene);
                var before = await File.ReadAllTextAsync(file);
                Assert.Contains("micro-optics-scene-v13",before);
                if (scene.Structures.Length > 0)
                {
                    Assert.Contains("\"Difference\"", before);
                    Assert.Contains("\"Intersection\"", before);
                    await File.WriteAllTextAsync(file, before.Replace("\"Difference\"", "1"));
                    await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(file));
                    await File.WriteAllTextAsync(file,before);
                }
                var loaded = await NanoSceneFile.LoadAsync(file);
                await NanoSceneFile.SaveAsync(file,loaded);
                Assert.Equal(before, await File.ReadAllTextAsync(file));
                await File.WriteAllTextAsync(file,before.Replace("scene-v13","scene-v12"));
                await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadAsync(file));
            }
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void UnsafeOrUnsupportedExtensionsAreRejectedBeforeTheFirstStep()
    {
        var d = Device;
        var f = d.Finite!;
        var p = d.Structures[0];
        var m = d.FieldMonitor!;
        foreach (var bad in new[]
        {
            d with { Finite = null },
            d with { Structures = [p with { Vertices = [new(1,1), new(1,1), new(0,0)] }] },
            d with { Structures = [p with { Vertices = [new(10,0),new(130,0),new(30,20)] }] },
            d with { Structures = [p with { Operation = (NanoOperation)99 }] },
            d with { Finite = f with { Source = new(-1) } },
            d with { Finite = f with { Source = new(140) } },
            d with { Finite = f with { Source = new(EndFs: 0) } },
            d with { Finite = f with { Source = new(RampFs: 3) } },
            d with { Finite = f with { Source = new(Amplitude: double.NaN) } },
            d with { FieldMonitor = m with { Section = null } },
            d with { FieldMonitor = m with { Plane = NanoFieldPlane.XY } },
            d with { FieldMonitor = m with { Section = m.Section! with { WidthNm = 300 } } },
            d with { FieldMonitor = m with { Section = m.Section! with { TiltDegrees = double.NaN } } },
            d with { Finite = f with { SizeXNm = 1000, SizeYNm = 1000, SizeZNm = 1000 } }
        }) Assert.Throws<InvalidDataException>(() => NanoFiniteSolver.Plan(bad));
    }
}
