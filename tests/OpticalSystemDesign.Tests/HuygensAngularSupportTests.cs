using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

public sealed class HuygensAngularSupportTests
{
    [Theory]
    [InlineData("340")]
    [InlineData("362")]
    [InlineData("444")]
    [InlineData("2158")]
    public async Task FinitePupilPreservesNativeGridAndFullThroughFocusCurves(string request)
    {
        var root = new DirectoryInfo(Environment.CurrentDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "OpticalSystemDesign.slnx")))
            root = root.Parent;
        Assert.NotNull(root);
        var reference = Path.Combine(root.FullName, "validation/rechecks/2026-12-13/seq/geometry/native-huygens.json");
        using var native = JsonDocument.Parse(await File.ReadAllBytesAsync(reference));
        var record = native.RootElement.GetProperty(request);
        var source = Path.Combine(root.FullName, "src/OpticalSystemDesign.App/Assets/SequentialExamples",
            record.GetProperty("lens").GetString()!);
        Assert.Equal(record.GetProperty("source").GetString(), Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(source))),
            ignoreCase: true);
        var set = await new ZemaxZmxImporter().ImportConfigurationSetFileAsync(source);
        var optic = set.Configurations[record.GetProperty("configuration").GetInt32() - 1];
        var wave = record.GetProperty("wave").GetInt32();
        var psf = new HuygensPsfAnalysis(optic, 32, 32, .00025, wave, 1).GenerateData();
        var grid = record.GetProperty("grid");
        Assert.Equal(1024, psf.Series!.Points.Count);
        for (var i = 0; i < 1024; i++)
        {
            var p = psf.Series.Points[i];
            Assert.Equal((i % 32 - 16) * .25, p.X, 12);
            Assert.Equal((i / 32 - 16) * .25, p.Y, 12);
            Assert.InRange(Math.Abs(p.Value!.Value - grid[i / 32][i % 32].GetDouble()), 0, 1e-8);
        }

        var settings = new MtfComputationSettings(32, 32, .00025, ZemaxCompatible: true,
            UseZemaxHuygensSemantics: true);
        var mtf = new MtfThroughFocusAnalysis(optic, MtfComputationMethod.Huygens, 50, .01, 5, settings,
            wave, 1).GenerateData();
        var focus = record.GetProperty("focus");
        var curves = record.GetProperty("mtf");
        Assert.Equal(2, mtf.SeriesList!.Count);
        for (var k = 0; k < 2; k++)
        {
            Assert.Equal(101, mtf.SeriesList[k].Points.Count);
            for (var i = 0; i < 101; i++)
            {
                var point = mtf.SeriesList[k].Points[i];
                Assert.Equal(focus[i].GetDouble(), point.X, 12);
                Assert.InRange(Math.Abs(curves[i][k].GetDouble() - point.Y), 0, 1e-5);
            }
        }
    }
}
