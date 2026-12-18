using System.Security.Cryptography;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;

namespace OpticalSystemDesign.Tests;

public sealed class BuiltInImageSimulationTests
{
    [Theory]
    [InlineData("彩色测试卡", ImageSimulationSourcePattern.ColorChart)]
    [InlineData("分辨率靶标", ImageSimulationSourcePattern.ResolutionTarget)]
    [InlineData("畸变网格", ImageSimulationSourcePattern.DistortionGrid)]
    [InlineData("西门子星", ImageSimulationSourcePattern.SiemensStar)]
    public void AllViewsKeepTheRequestedRaster(string name, ImageSimulationSourcePattern pattern)
    {
        var runtime = new WorkbenchRuntime(Optic.CreateCookeTriplet());
        foreach (var (width, height, rotation) in new[] { (2, 2, 0), (8, 8, 0), (15, 15, 0), (3, 11, 90), (13, 2, 270) })
        {
            var source = ImageSimulationEngine.CreateSourceImage(pattern, width, height);
            Assert.Equal((width, height), (source.Width, source.Height));
            Assert.Contains(source.Values.Cast<double>(), value => value != source[0, 0, 0]);
            var (outWidth, outHeight) = rotation == 0 ? (width, height) : (height, width);
            foreach (var display in new[] { "源位图", "PSF 网格", "仿真图" })
            {
                var settings = runtime.MergeAnalysisSettings("Image Simulation", new Dictionary<string, string>
                {
                    ["SourceMode"] = "内置图像",
                    ["SourceImage"] = name,
                    ["DisplayAs"] = display,
                    ["ImageWidth"] = width.ToString(),
                    ["ImageHeight"] = height.ToString(),
                    ["SourceRotation"] = rotation == 0 ? "无" : $"{rotation}°",
                    ["FieldHeight"] = "1",
                    ["RelativeIllumination"] = "false",
                    ["AberrationMode"] = "无",
                    ["PsfGridRows"] = "1",
                    ["PsfGridColumns"] = "1",
                    ["NumRays"] = "8 x 8",
                    ["PsfSize"] = "8 x 8",
                    ["DistortionGridSize"] = "5",
                    ["DistortionPolynomialDegree"] = "1"
                });
                var data = runtime.BuildAnalysisData("Image Simulation", settings);
                Assert.Equal(AnalysisOutcome.Success, data.Outcome);
                Assert.Equal($"(1, 3, {outHeight}, {outWidth})", data.Values["OutputShape"]);
                var points = Assert.Single(Assert.Single(data.PlotPanes!).Series).Points;
                Assert.Equal(outWidth * outHeight, points.Count);
                Assert.Equal((outWidth - 1d, outHeight - 1d), (points.Max(p => p.X), points.Max(p => p.Y)));
                if (display != "源位图") continue;
                Assert.Equal(pattern.ToString(), data.Values["SourcePattern"]);
                for (var y = 0; y < height; y++)
                    for (var x = 0; x < width; x++)
                    {
                        var (row, col) = rotation switch
                        {
                            90 => (x, height - 1 - y),
                            270 => (width - 1 - x, y),
                            _ => (y, x)
                        };
                        var pixel = points[row * outWidth + col];
                        Assert.Equal(source[0, y, x], pixel.Red);
                        Assert.Equal(source[1, y, x], pixel.Green);
                        Assert.Equal(source[2, y, x], pixel.Blue);
                    }
            }
        }
    }

    [Fact]
    public async Task SourcePreviewWorksWithBlankLensAndUntraceableBinocularField()
    {
        var binocular = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(
            ProductDependencyArchitectureTests.RepositoryRoot(),
            "src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal/Binocular_System.ZMX"));
        var source = ImageSimulationEngine.CreateTestChart(8, 3);
        foreach (var optic in new[] { Optic.CreateBlank(), binocular })
        {
            var runtime = new WorkbenchRuntime(optic);
            var settings = runtime.MergeAnalysisSettings("Image Simulation", new Dictionary<string, string>
            {
                ["SourceMode"] = "内置图像",
                ["SourceImage"] = "彩色测试卡",
                ["DisplayAs"] = "源位图",
                ["ImageWidth"] = "8",
                ["ImageHeight"] = "3",
                ["FieldHeight"] = "10",
                ["SourceFlip"] = "水平",
                ["SourceRotation"] = "90°",
                ["Oversampling"] = "2 x",
                ["GuardBand"] = "4",
                ["AberrationMode"] = "几何的",
                ["RelativeIllumination"] = "true"
            });
            var data = runtime.BuildAnalysisData("Image Simulation", settings);
            Assert.Equal(AnalysisOutcome.Success, data.Outcome);
            Assert.Equal("Built-in", data.Values["SourceMode"]);
            Assert.Equal("Geometric", data.Values["RequestedAberrationMode"]);
            Assert.False(data.Values.ContainsKey("EffectiveAberrationMode"));
            Assert.False(data.Values.ContainsKey("Pipeline"));
            Assert.Equal("(1, 3, 24, 14)", data.Values["OutputShape"]);
            var points = Assert.Single(Assert.Single(data.PlotPanes!).Series).Points;
            for (var row = 0; row < 24; row++)
                for (var col = 0; col < 14; col++)
                {
                    var border = row < 4 || row >= 20 || col < 4 || col >= 10;
                    var expected = border ? 0 : source[0, 2 - (col - 4) / 2, 7 - (row - 4) / 2];
                    Assert.Equal(expected, points[row * 14 + col].Red);
                }
        }
    }

    [Theory]
    [InlineData(1025, 1025, 1, 0, 0)]
    [InlineData(512, 513, 2, 0, 0)]
    [InlineData(2, 2, 1, 2048, 1025)]
    public void PreviewStillEnforcesSourcePreparedAndDetectorBudgets(
        int width, int height, int oversampling, int outputWidth, int outputHeight)
    {
        var analysis = new ImageSimulationAnalysis(Optic.CreateBlank(), new()
        {
            DisplayAs = "Source",
            ImageWidth = width,
            ImageHeight = height,
            Padding = 0,
            Oversampling = oversampling,
            OutputWidth = outputWidth,
            OutputHeight = outputHeight
        });
        Assert.Throws<ArgumentOutOfRangeException>(() => analysis.GenerateData());
    }

    [Theory]
    [InlineData(ImageSimulationSourcePattern.ColorChart, "11336A474E54051AFB24CA127D7BB1E05AEB5586B4B4AEB36EC0C1E530B70829")]
    [InlineData(ImageSimulationSourcePattern.ResolutionTarget, "87957797CF4E089F60CD6575E981A00B4BCF9E652675F33CEC4C283CD3A1B189")]
    [InlineData(ImageSimulationSourcePattern.DistortionGrid, "7AC25032A5729E7054D9FD80900C654B70038939BBA33BB342D5B1B7C7D13203")]
    [InlineData(ImageSimulationSourcePattern.SiemensStar, "D024C53E5CDA6EE6E7ED1213D5CD21AA8735057EA78E05FF7E998D47EEAFA1A5")]
    public void StandardChartsRetainTheirPixelsAndNarrowChartsFitTheUiLimit(
        ImageSimulationSourcePattern pattern, string previousDigest)
    {
        // Pre-change release, 64 x 48, channel-major RGB doubles.
        var chart = ImageSimulationEngine.CreateSourceImage(pattern, 64, 48);
        var bytes = new byte[Buffer.ByteLength(chart.Values)];
        Buffer.BlockCopy(chart.Values, 0, bytes, 0, bytes.Length);
        Assert.Equal(previousDigest, Convert.ToHexString(SHA256.HashData(bytes)));
        var narrow = ImageSimulationEngine.CreateSourceImage(pattern, 2, 2048);
        Assert.Equal((2, 2048), (narrow.Width, narrow.Height));
    }
}
