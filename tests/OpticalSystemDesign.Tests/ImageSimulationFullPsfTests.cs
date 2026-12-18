using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Services;
using Xunit.Abstractions;
using AnalysisOutcome = OpticalSystemDesign.Application.Contracts.AnalysisOutcome;

namespace OpticalSystemDesign.Tests;

public sealed class ImageSimulationFullPsfTests(ITestOutputHelper log)
{
    [Fact]
    public void ImageSettingsDoNotExposeTheRetiredLowRankApproximation()
    {
        using var app = OpticalSystemDesign.Application.Services.WorkbenchApplication.Create("blank");
        Assert.DoesNotContain(app.Analyses.GetParameters("Image Simulation"), p => p.Key == "EigenPsfComponents");
        // A saved legacy field is accepted on intake; formal synthesis does not
        // use it to discard any of the physically sampled kernels.
        Assert.NotNull(app.Analyses.MergeSettings("Image Simulation", new Dictionary<string, string> { { "EigenPsfComponents", "3" } }));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public void EveryFieldRetainsItsIndependentImpulseInsteadOfLosingLowRankModes(int size, bool angular)
    {
        var samples = new double[9, size * size];
        for (var field = 0; field < 9; field++) samples[field, field] = field + 1;
        for (var field = 0; field < 9; field++)
        {
            var source = new double[11, 11];
            var x = 3 + (field % 3) * 2; var y = 3 + (field / 3) * 2;
            source[y, x] = 1;
            var result = ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 3, 3, size, 3, angular);
            var targetX = x + field % size - (angular ? size / 2 : (size - 1) / 2);
            var targetY = y + field / size - (size - 1) / 2;
            Assert.Equal(1, result.Values[targetY, targetX], 14);
            Assert.Equal(1, result.Values.Cast<double>().Sum(), 14);
            Assert.Equal(0, result.CorrectedKernelCount);
            Assert.Equal(0, result.MaximumNegativeMass);
        }
    }

    [Fact]
    public void MidFieldIsTheConvexCombinationOfCompletePhysicalKernels()
    {
        var source = new double[9, 9]; source[4, 4] = 2;
        var samples = new double[4, 9];
        foreach (var field in Enumerable.Range(0, 4)) samples[field, 2 * field] = 1;
        var result = ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 2, 2, 3);
        foreach (var tap in new[] { 0, 2, 4, 6 })
            Assert.Equal(.5, result.Values[3 + tap / 3, 3 + tap % 3], 14);
        Assert.Equal(2, result.Values.Cast<double>().Sum(), 14);
    }

    [Theory]
    [InlineData(3, 4, 8, true, true, 2, true)]
    [InlineData(3, 1, 7, false, false, 0, true)]
    [InlineData(1, 3, 6, false, true, 1, false)]
    [InlineData(1, 1, 1, true, false, 0, false)]
    public void SparseAndDenseRowsMatchEveryUncompressedTapBeforeAndAfterMutation(
        int rows, int columns, int size, bool angular, bool fieldsAtEdges, int padding, bool includeHalo)
    {
        const int w = 13, h = 9;
        var random = new Random(61);
        var source = new double[h, w];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                source[y, x] = random.NextDouble();
        var samples = new double[rows * columns, size * size];
        foreach (bool dense in new[] { false, true })
        {
            var mass = new double[rows * columns];
            for (int f = 0; f < mass.Length; f++)
                for (int i = 0; i < size * size; i++)
                {
                    // Isolated taps, empty rows, disjoint runs and occupied last columns.
                    bool lit = dense || i == 0 || i == size * size - 1 ||
                        i / size % 2 == 0 && (i % size == 2 + f % 2 || i % size >= size - 2);
                    samples[f, i] = lit ? random.NextDouble() : 0;
                    mass[f] += samples[f, i];
                }
            int halo = includeHalo ? 1 : 0;
            var expected = new double[h + 2 * halo, w + 2 * halo];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double u = ImageSimulationEngine.SampledFieldPosition(x - padding, w - 2 * padding, columns, fieldsAtEdges);
                    double v = ImageSimulationEngine.SampledFieldPosition(y - padding, h - 2 * padding, rows, fieldsAtEdges);
                    int left = Math.Min((int)u, Math.Max(0, columns - 2)), right = Math.Min(left + 1, columns - 1);
                    int top = Math.Min((int)v, Math.Max(0, rows - 2)), bottom = Math.Min(top + 1, rows - 1);
                    double fx = u - left, fy = v - top, total = 0;
                    int[] fields = [top * columns + left, top * columns + right, bottom * columns + left, bottom * columns + right];
                    double[] weights = [(1 - fx) * (1 - fy), fx * (1 - fy), (1 - fx) * fy, fx * fy];
                    for (int k = 0; k < 4; k++) total += weights[k] * mass[fields[k]];
                    for (int i = 0; i < size * size; i++)
                    {
                        int tx = x + halo + i % size - (angular ? size / 2 : (size - 1) / 2);
                        int ty = y + halo + i / size - (size - 1) / 2;
                        double value = 0;
                        for (int k = 0; k < 4; k++) value += weights[k] * samples[fields[k], i];
                        if ((uint)tx < expected.GetLength(1) && (uint)ty < expected.GetLength(0))
                            expected[ty, tx] += source[y, x] * (value / total);
                    }
                }
            var actual = ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, rows, columns, size,
                padding, angular, fieldsAtEdges, includeHalo);
            Assert.Equal(expected.Cast<double>().ToArray(), actual.Values.Cast<double>().ToArray());
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 3)]
    [InlineData(3, 1)]
    public void DegenerateFieldAxesRemainNormalizedAndKeepActualEdgeLoss(int rows, int columns)
    {
        var samples = new double[rows * columns, 9];
        for (var f = 0; f < rows * columns; f++) { samples[f, 4] = 1; samples[f, 5] = 1; }
        var source = new double[5, 5]; source[2, 4] = 3;
        var result = ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, rows, columns, 3);
        Assert.Equal(1.5, result.Values[2, 4], 14);
        Assert.Equal(1.5, result.Values.Cast<double>().Sum(), 14);
    }

    [Fact]
    public void InvalidKernelsAreRejectedWithoutClippingAndCancellationRemainsEffective()
    {
        var source = new double[5, 5]; source[2, 2] = 1;
        var samples = new double[1, 9]; samples[0, 4] = 1; samples[0, 5] = -.01;
        Assert.Throws<AnalysisDataUnavailableException>(() => ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 1, 1, 3));
        samples[0, 5] = 0; source[2, 2] = double.NaN;
        Assert.Throws<ArgumentException>(() => ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 1, 1, 3));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        using var scope = ComputationCancellation.Push(cancellation.Token);
        Assert.Throws<OperationCanceledException>(() => ImageSimulationEngine.ConvolveSampledPsfGrid(new double[5, 5], samples, 1, 1, 3));
    }

    [Theory]
    [InlineData("Binocular_System")]
    [InlineData("Beam Expander")]
    [InlineData("Example 2, Double Gauss Experimental Arrangement")]
    public async Task FormalImageDoesNotDependOnTheRetainedEigenDiagnosticRank(string name)
    {
        var root = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), "src/OpticalSystemDesign.App/Assets/SequentialExamples");
        var path = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Single(p =>
            Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(p) == name);
        var optic = await new ZemaxZmxImporter().ImportFileAsync(path);
        var source = ImageSimulationEngine.CreateSourceImage(ImageSimulationSourcePattern.ColorChart, 19, 13);
        ImageSimulationConfig Config(int rank) => new()
        {
            AberrationMode = "Geometric",
            NumRays = 32,
            PsfSize = 32,
            PsfGridRows = 3,
            PsfGridColumns = 3,
            Components = rank,
            Padding = 2,
            FieldHeight = optic.ImageSpaceAfocal ? .1 : 1,
            UseRelativeIllumination = true
        };
        var a = ImageSimulationEngine.Simulate(optic, source, Config(1));
        var b = ImageSimulationEngine.Simulate(optic, source, Config(9));
        Assert.Equal(a.Simulated.Values.Cast<double>().ToArray(), b.Simulated.Values.Cast<double>().ToArray());
        Assert.Equal(0, a.PsfIntensityCorrectionCount);
        Assert.Equal(0, b.PsfIntensityCorrectionCount);
    }

    [Theory]
    [InlineData("Binocular_System", "2.1213203")]
    [InlineData("Beam Expander", "0.1")]
    public async Task FullResolutionRgbImageRetainsEveryPixelAfterProjectReopen(string name, string height)
    {
        var root = ProductDependencyArchitectureTests.RepositoryRoot();
        var examples = Path.Combine(root, "src/OpticalSystemDesign.App/Assets/SequentialExamples");
        var original = Directory.EnumerateFiles(examples, "*", SearchOption.AllDirectories).Single(p =>
            Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(p) == name);
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var project = files.Path("full-image.staropt");
        using var before = WorkbenchApplication.Create(userCatalogDirectory: files.Path("catalog-before"));
        await before.Documents.OpenAsync(original);
        var settings = before.Analyses.MergeSettings("Image Simulation", new Dictionary<string, string>
        {
            ["SourceMode"] = "外部位图",
            ["SourceFile"] = Path.Combine(examples, "Images/Demo picture -  640 x 480.bmp"),
            ["PreviewReduction"] = "1",
            ["ImageWidth"] = "640",
            ["ImageHeight"] = "480",
            ["FieldHeight"] = height,
            ["Oversampling"] = "无",
            ["GuardBand"] = "无",
            ["WavelengthNumber"] = "RGB",
            ["NumRays"] = "32 x 32",
            ["PsfSize"] = "32 x 32",
            ["PsfGridRows"] = "3",
            ["PsfGridColumns"] = "3",
            ["AberrationMode"] = "几何的",
            ["RelativeIllumination"] = "true",
            ["ApplyFixedApertures"] = "true"
        });
        var a = await before.Analyses.RunAsync(new(Guid.NewGuid(), 1, "Image Simulation", settings));
        await before.Documents.SaveAsync(project);
        using var after = WorkbenchApplication.Create(userCatalogDirectory: files.Path("catalog-after"));
        await after.Documents.OpenAsync(project);
        // Reuse the explicit sampling settings, in a new application with no
        // analysis cache. This verifies the saved optical model independently.
        var b = await after.Analyses.RunAsync(new(Guid.NewGuid(), 1, "Image Simulation", settings));
        Assert.True(a.View.Outcome == AnalysisOutcome.Success, a.View.OutcomeReason);
        Assert.True(b.View.Outcome == AnalysisOutcome.Success, b.View.OutcomeReason);
        var first = a.View.Series.SelectMany(s => s.Points).Where(p => p.Red.HasValue).ToArray();
        var reopened = b.View.Series.SelectMany(s => s.Points).Where(p => p.Red.HasValue).ToArray();
        Assert.Equal(640 * 480, first.Length); Assert.Equal(first.Length, reopened.Length);
        double maximum = 0;
        for (var i = 0; i < first.Length; i++)
        {
            Assert.Equal(first[i].X, reopened[i].X); Assert.Equal(first[i].Y, reopened[i].Y);
            maximum = Math.Max(maximum, Math.Abs(first[i].Red!.Value - reopened[i].Red!.Value));
            maximum = Math.Max(maximum, Math.Abs(first[i].Green!.Value - reopened[i].Green!.Value));
            maximum = Math.Max(maximum, Math.Abs(first[i].Blue!.Value - reopened[i].Blue!.Value));
        }
        log.WriteLine($"{name}: all 921600 full-resolution RGB values, reopen maximum {maximum:G17}");
        Assert.InRange(maximum, 0, 1e-12);
    }

    [CudaTheory]
    [InlineData(4, 0, false, false)]
    [InlineData(19, 3, false, false)]
    [InlineData(20, 3, true, false)]
    [InlineData(20, 3, true, true)]
    public void CompleteGridInterpolationKeepsTheSamePowerAndEdgesOnHardware(int size, int padding, bool angular, bool fieldsAtEdges)
    {
        var source = new double[192, 256];
        for (var y = padding; y < 192 - padding; y++) for (var x = padding; x < 256 - padding; x++)
            source[y, x] = (x + y) % 7 == 0 ? 0 : .2 + (x % 17) / 17d;
        var samples = new double[6, size * size];
        for (var field = 0; field < 6; field++) for (var tap = 0; tap < size * size; tap++)
            samples[field, tap] = .1 + ((tap * 13 + field * 7) % 31) / 31d;
        PsfIntensityConvolutionResult cpu;
        using (var session = new AnalysisGpuSession(false))
            cpu = ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 2, 3, size, padding, angular, fieldsAtEdges);
        using var gpu = new AnalysisGpuSession(true);
        var actual = ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 2, 3, size, padding, angular, fieldsAtEdges);
        Assert.NotNull(gpu.UsedDevice);
        var maximum = actual.Values.Cast<double>().Zip(cpu.Values.Cast<double>(), (a, b) => Math.Abs(a - b)).Max();
        log.WriteLine($"{gpu.UsedDevice}: complete PSF grid maximum absolute difference {maximum:G17}");
        Assert.InRange(maximum, 0, 1e-12);
        Assert.Equal(0, actual.CorrectedKernelCount);
        source[padding + 2, padding + 2] = double.NaN;
        Assert.Throws<ArgumentException>(() => ImageSimulationEngine.ConvolveSampledPsfGrid(source, samples, 2, 3, size, padding, angular, fieldsAtEdges));
    }
}
