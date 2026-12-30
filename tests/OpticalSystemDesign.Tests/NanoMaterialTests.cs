using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.MicroOptics;

namespace OpticalSystemDesign.Tests;

public sealed class NanoMaterialTests
{
    private static string PathTo(string file) => Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
        "validation", "rechecks", "2026-12-30", "meep-materials", file);

    private static double[] Native(string name, string field) => File.ReadLines(PathTo(name+".native.txt"))
        .Single(line => line.StartsWith(field+",",StringComparison.Ordinal))
        .Split(',').Skip(1).Select(v => double.Parse(v,CultureInfo.InvariantCulture)).ToArray();

    private static void Check(double[] expected, double[] actual, params double[] tolerance)
    {
        Assert.Equal(expected.Length,actual.Length);
        for (int i = 0; i < actual.Length; i++)
            Assert.InRange(Math.Abs(expected[i]-actual[i]),0,tolerance.Length == 1 ? tolerance[0] : tolerance[i]);
    }

    [Theory]
    [InlineData("tensor")]
    [InlineData("subpixel")]
    [InlineData("poles")]
    [InlineData("gyro")]
    [InlineData("saturated")]
    [InlineData("noise")]
    [InlineData("atom")]
    [InlineData("beam")]
    [InlineData("custom")]
    [InlineData("grid")]
    [InlineData("array")]
    [InlineData("faces")]
    [InlineData("periodic")]
    public async Task MatchesMeepAtIdenticalResolutionAndRoundTrips(string name)
    {
        var scene = await NanoSceneFile.LoadAsync(PathTo(name+".micro.json"));
        var data = NanoFiniteSolver.Calculate(scene);
        var path = Path.GetTempFileName();
        try
        {
            await NanoSceneFile.SaveProjectAsync(path,new(scene,[],data));
            var json = await File.ReadAllTextAsync(path);
            Assert.Contains("micro-optics-scene-v16",json);
            var result = (await NanoSceneFile.LoadProjectAsync(path)).FiniteField!;
            Assert.Equal(Native(name,"steps")[0], (double)result.Step);
            var r = result.Radiation!;
            double[] Pair(Complex x) => [x.Real,x.Imaginary];
            Check(Native(name,"surface"),[r.Flux,r.ForceX,r.ForceY,r.ForceZ],1e-12);
            if (name != "beam")
                Check(Native(name,"density"),[r.Ldos!.Value,..Pair(r.F),..Pair(r.J)],2e-10,1e-6,1e-6,1e-12,1e-12);
            Check(Native(name,"radiation"),r.FarField.SelectMany(Pair).ToArray(),1e-12);
            var eps = result.AllFields().Last();
            int center = eps.Width*eps.Height/2;
            Check(Native(name,"eps"),new[]{center+1+eps.Width,center-2,center+1}
                .SelectMany(j=>Pair(eps.Dielectric!.Permittivity[j])).ToArray(),1e-12);
            if (name is "array" or "grid")
            {
                var energy = Assert.IsType<NanoEnergy>(r.Energy);
                Check(Native(name,"energy"),[energy.Electric,energy.Magnetic,energy.Total],1e-12);
                await NanoFdtdCsv.ExportAsync(path,NanoFdtdTable.Diagnostics,result);
                var rows = await File.ReadAllLinesAsync(path);
                Assert.Contains(",Ue,Um,U,flux_grid",rows[0]);
                Assert.Equal(rows[0].Split(',').Length,rows[1].Split(',').Length);
            }
            await File.WriteAllTextAsync(path,json.Replace("micro-optics-scene-v16","micro-optics-scene-v15"));
            await Assert.ThrowsAsync<InvalidDataException>(() => NanoSceneFile.LoadProjectAsync(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task EigenfrequencyAndFieldsMatchThreeMeepIterationsWithoutClaimingConvergence()
    {
        var scene = await NanoSceneFile.LoadAsync(PathTo("eigen.micro.json"));
        var data = NanoFiniteSolver.Calculate(scene);
        var path = Path.GetTempFileName();
        try
        {
            await NanoSceneFile.SaveProjectAsync(path, new(scene, [], data));
            var restored = (await NanoSceneFile.LoadProjectAsync(path)).FiniteField!;
            var search = Assert.IsType<NanoEigenEstimate>(restored.ContinuousWave!.Eigen);
            Assert.Equal(3, search.Steps);
            Assert.False(search.Converged);
            Assert.True(restored.ContinuousWave.RelativeResidual <= 1e-10);
            Check(Native("eigen","frequency"),[search.Frequency.Real,search.Frequency.Imaginary],1e-7);
            Assert.Equal(6,restored.AllFields().Count());
            foreach (var map in restored.AllFields())
            {
                var values = new[] { (1,3),(3,3),(4,2) }.Select(p => map.Values[p.Item1+p.Item2*map.Width]);
                Check(Native("eigen",map.Monitor.Component.ToString()),
                    values.SelectMany(z => new[] { z.Real,z.Imaginary }).ToArray(),1e-7);
            }
            await NanoFdtdCsv.ExportAsync(path,NanoFdtdTable.Field,restored);
            var rows = await File.ReadAllLinesAsync(path);
            var header = rows[0].Split(',');
            int index = Array.IndexOf(header,"eigen_converged");
            Assert.True(index > 0);
            Assert.Equal(header.Length,rows[1].Split(',').Length);
            Assert.Equal("False",rows[1].Split(',')[index]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task StrongDampingCaseReproducesGrowthButIsNotAConvergenceCheck()
    {
        var input = await NanoSceneFile.LoadAsync(PathTo("sat.micro.json"));
        var reference = Native("sat","samples");
        var samples = new List<double>();
        NanoFdtd.RunFinite(input,null,default,null,(step,read) =>
        {
            if (step is 100 or 400 or 800 or 3900) samples.Add(read(NanoFieldComponent.Ex,20,0,0));
        });
        Check(reference[..3],samples.Take(3).ToArray(),1e-12);
        Assert.True(Math.Abs(reference[^1]) > 1e4 && Math.Abs(samples[^1]) > 1e4);
    }

    [Fact]
    public async Task InvalidInputsAreRejectedBeforeStepping()
    {
        var s = await NanoSceneFile.LoadAsync(PathTo("custom.micro.json"));
        var d = s.Finite!;
        var profile = d.Source!;
        var current = profile.Current!;
        var bad = new NanoMeepMedium(NanoMaterial.Silica, default,NanoTensor.Isotropic(1),[],[]);
        foreach (var invalid in new[] {
            d with { Boundaries = new(XLow: NanoWall.Periodic) },
            d with { Media = [bad] },
            d with { Media = [bad,bad] },
            d with { Source = profile with { Current = current with { HalfStepFs = 1 } } },
            d with { Source = profile with { Amplitudes = new(2,3,4,[Complex.One]) } },
            d with { Source = profile with { Beam = new(default,default,50,default) } },
            d with { VerifyMesh = true },
            d with { Radiation = d.Radiation! with { EnergyVolume = new(default,new(1000,1,1)) } } } )
            Assert.Throws<InvalidDataException>(() => NanoFiniteSolver.Plan(s with { Finite = invalid }));
        // The companion zero-current.ctl yields a nonfinite LDOS in Meep.
        var values = current.Values.ToArray();
        values[2] = Complex.Zero;
        Assert.Throws<ArithmeticException>(() => NanoFiniteSolver.Calculate(s with
        {
            Finite = d with { Source = profile with { Current = current with { Values = values } } }
        }));
    }

    [Fact]
    public void LapackColumnPivotAndSingularMatrix()
    {
        double[] a = [0,2,1,1,1,0,3,2,1];
        var input = a.ToArray();
        NanoMeepLapack.Invert(a,3);
        for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
            Assert.Equal(i == j ? 1d : 0d,Enumerable.Range(0,3).Sum(k => input[3*i+k]*a[3*k+j]),12);
        Assert.Throws<ArithmeticException>(() => NanoMeepLapack.Invert([1,2,2,4],2));
    }
}
