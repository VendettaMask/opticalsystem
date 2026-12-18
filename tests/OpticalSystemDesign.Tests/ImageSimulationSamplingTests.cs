using System.Reflection;
using System.Text.Json;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Tests;

public sealed class ImageSimulationSamplingTests
{
    [Theory]
    [InlineData(1, 640, 480)]
    [InlineData(2, 320, 240)]
    [InlineData(4, 160, 120)]
    [InlineData(8, 80, 60)]
    public async Task GridFollowsTheExternalBitmapAndItsPreview(int reduction, int width, int height)
    {
        var folder = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "src/OpticalSystemDesign.App/Assets/SequentialExamples");
        var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(folder, "Afocal/Binocular_System.ZMX"));
        var runtime = new WorkbenchRuntime(optic);
        var factory = typeof(WorkbenchRuntime).GetMethod("CreateAnalysis", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var display in new[] { "源位图", "PSF 网格", "仿真图" })
        {
            var settings = runtime.MergeAnalysisSettings("Image Simulation", new Dictionary<string, string>
            {
                ["SourceMode"] = "外部位图",
                ["SourceFile"] = Path.Combine(folder, "Images/Demo picture -  640 x 480.bmp"),
                ["PreviewReduction"] = reduction.ToString(),
                ["ImageWidth"] = "64",
                ["ImageHeight"] = "48",
                ["FieldHeight"] = "2.1213203",
                ["DisplayAs"] = display,
                ["AberrationMode"] = "无",
                ["RelativeIllumination"] = "false"
            });
            var analysis = Assert.IsType<ImageSimulationAnalysis>(factory.Invoke(runtime, ["Image Simulation", settings]));
            var data = analysis.GenerateData();
            var pane = Assert.Single(data.PlotPanes!);
            Assert.Equal(width * height, Assert.Single(pane.Series).Points.Count);
            Assert.Equal(reduction, data.Values["PreviewReduction"]);
            Assert.Equal($"(1, 3, {height}, {width})", data.Values["OutputShape"]);
        }
    }

    [Fact]
    public async Task AfocalPsfGridUsesTheCapturedPixelOriginInEveryRgbBand()
    {
        var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(),
            "src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal/Binocular_System.ZMX"));
        var raster = ImageSimulationEngine.RenderPsfGrid(optic, new()
        {
            ImageWidth = 640,
            ImageHeight = 480,
            FieldHeight = 2.1213203,
            Padding = 0,
            NumRays = 32,
            PsfSize = 32,
            PsfGridRows = 3,
            PsfGridColumns = 3,
            AberrationMode = "Geometric",
            UseRelativeIllumination = true
        });
        for (var c = 0; c < 3; c++)
        {
            var peak = (from y in Enumerable.Range(160, 160)
                        from x in Enumerable.Range(213, 213)
                        select (X: x, Y: y, Value: raster[c, y, x])).MaxBy(v => v.Value);
            // Independent RGB PSF-grid capture: center field peaks at (319,240).
            Assert.Equal((319, 240), (peak.X, peak.Y));
        }
    }

    [Fact]
    public void GeometricBudgetCountsBinnedRaysAndStillRejectsUnexecutedOrExcessiveWork()
    {
        var source = new RgbImage(new double[3, 480, 640]);
        ImageSimulationConfig Config(string mode, int rays = 128, int rows = 3, int columns = 3) => new()
        { Padding = 0, NumRays = rays, PsfSize = 32, PsfGridRows = rows, PsfGridColumns = columns, Components = 3, AberrationMode = mode };
        AnalysisResourceLimits.ValidateImageSimulation(source, Config("Geometric"), angularImageSpace: true);
        Assert.Throws<ArgumentOutOfRangeException>(() => AnalysisResourceLimits.ValidateImageSimulation(source, Config("Diffraction"), angularImageSpace: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => AnalysisResourceLimits.ValidatePsfConfiguration(Config("Geometric", 512, 15, 15)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AnalysisResourceLimits.ValidateImageSimulation(
            new RgbImage(new double[3, 1025, 1025]), Config("Geometric"), angularImageSpace: true));
    }

    [Fact]
    public void DetectorOutputHasItsOwnBudgetWithoutChangingSourceOrConvolutionLimits()
    {
        ImageSimulationConfig Config(int width = 1280, int height = 960, int oversampling = 1) =>
            new() { OutputWidth = width, OutputHeight = height, Oversampling = oversampling, Padding = 0 };
        var config = Config();
        Assert.Equal((640, 480, 1280, 960), AnalysisResourceLimits.ResolveImageSimulationDimensions(640, 480, config));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AnalysisResourceLimits.ResolveImageSimulationDimensions(1025, 1025, config));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AnalysisResourceLimits.ResolveImageSimulationDimensions(640, 480,
                Config(oversampling: 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AnalysisResourceLimits.ResolveImageSimulationDimensions(640, 480,
                Config(2048, 1025)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AnalysisResourceLimits.ResolveImageSimulationDimensions(640, 480,
                Config(4097, 1)));
    }

    [Fact]
    public async Task NativeFineBarsRemainFullResolutionWithTheOriginalDetectorAndAllThreeFields()
    {
        var root = ProductDependencyArchitectureTests.RepositoryRoot();
        var folder = Path.Combine(root, "src/OpticalSystemDesign.App/Assets/SequentialExamples");
        using var workspace = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "workspaces.json")));
        var entry = workspace.RootElement.EnumerateObject().Single(p => p.Name.Contains("Example 5, spatially"));
        var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(folder, entry.Name));
        var runtime = new WorkbenchRuntime(optic);
        var windows = Windows(entry.Value.GetProperty("layout")).Where(w => w.GetProperty("kind").GetString() == "Image Simulation").ToArray();
        Assert.Equal(3, windows.Length);
        foreach (var window in windows)
        {
            var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(window.GetProperty("settings").GetRawText())!;
            Assert.False(settings.ContainsKey("PreviewReduction"));
            settings["SourceFile"] = Path.Combine(folder, "Images", settings["SourceFile"]);
            settings = runtime.MergeAnalysisSettings("Image Simulation", settings);
            var analysis = typeof(WorkbenchRuntime).GetMethod("CreateAnalysis", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(runtime, ["Image Simulation", settings])!;
            var config = (ImageSimulationConfig)analysis.GetType().GetField("_config", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(analysis)!;
            Assert.Equal(201, config.SourceImage!.Width); Assert.Equal(201, config.SourceImage.Height);
            Assert.Equal(0, config.SourceImage.Values.Cast<double>().Min()); Assert.Equal(1, config.SourceImage.Values.Cast<double>().Max());
            Assert.Equal(1000, config.OutputWidth); Assert.Equal(1000, config.OutputHeight); Assert.Equal(.005, config.PixelSizeMillimeters);
            Assert.Equal(5, config.FieldHeight); Assert.Equal("Geometric", config.AberrationMode);
        }
    }
    private static IEnumerable<JsonElement> Windows(JsonElement pane)
    {
        if (pane.TryGetProperty("windows", out var windows)) foreach (var w in windows.EnumerateArray()) yield return w;
        if (pane.TryGetProperty("children", out var children)) foreach (var c in children.EnumerateArray()) foreach (var w in Windows(c)) yield return w;
    }
    [Fact]
    public async Task AnUnresolvedWorkingPupilUsesTheDisclosedRealGeometricPsfFallback()
    {
        var folder = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), "src/OpticalSystemDesign.App/Assets/SequentialExamples");
        var optic = await new ZemaxZmxImporter().ImportFileAsync(Path.Combine(folder, "Image Simulation/Example 2, Double Gauss Experimental Arrangement.ZMX"));
        var basis = ImageSimulationEngine.GenerateBasis(optic, new Wavelength { Nanometers = 535 }, new ImageSimulationConfig
        {
            ImageWidth = 640,
            ImageHeight = 480,
            Padding = 0,
            FieldHeight = 54,
            NumRays = 32,
            PsfSize = 8,
            PsfGridRows = 3,
            PsfGridColumns = 3,
            Components = 3,
            PixelSizeMillimeters = 1,
            AberrationMode = "Diffraction",
            UseRelativeIllumination = false
        });
        Assert.True(basis.GeometricFallbackCount > 0);
        Assert.Contains("Geometric", basis.EffectiveModes!);
        Assert.All(basis.MeanPsf.Cast<double>(), v => Assert.True(double.IsFinite(v) && v >= 0));
        Assert.Equal(1, basis.MeanPsf.Cast<double>().Sum(), 12);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(.4)]
    public void FixedDetectorPitchIsIndependentOfSourceAndCentersOnTheSelectedField(double center)
    {
        var optic = Cone();
        var grid = ImageSimulationEngine.GenerateDistortionGrid(optic, optic.Wavelengths[0], 5, 5,
            numGridPoints: 3, degree: 1, halfFieldX: .5, halfFieldY: .5, fieldCenterY: center,
            detectorPitch: .25, detectorWidth: 9, detectorHeight: 9);
        Assert.Equal(9, grid.GetLength(0));
        Assert.InRange(Math.Abs(grid[4, 4].X), 0, 1e-12);
        Assert.InRange(Math.Abs(grid[4, 4].Y), 0, 1e-12);
        Assert.InRange(Math.Abs(grid[4, 8].X + 1), 0, 1e-12);
        Assert.InRange(Math.Abs(grid[0, 4].Y - 1), 0, 1e-12);
        var wider = ImageSimulationEngine.GenerateDistortionGrid(optic, optic.Wavelengths[0], 5, 5,
            numGridPoints: 3, degree: 1, halfFieldX: .5, halfFieldY: .5, fieldCenterY: center,
            detectorPitch: .5, detectorWidth: 9, detectorHeight: 9);
        Assert.InRange(Math.Abs(wider[4, 8].X + 2), 0, 1e-12);
    }

    [Fact]
    public void SourceConvolutionAndDetectorSamplingHaveIndependentDimensions()
    {
        var source = new double[1, 5, 5];
        for (var y = 0; y < 5; y++) for (var x = 0; x < 5; x++) source[0, y, x] = (x % 2 == 0 ? 1 : 0);
        var result = ImageSimulationEngine.Simulate(Cone(), new(source), Config(illumination: false, output: 9, pitch: .25));
        Assert.Equal(9, result.Simulated.Width); Assert.Equal(9, result.Simulated.Height);
        // All five source bars survive on the finer detector; their interpolation
        // is based on a traced physical lattice, not a final arbitrary resize.
        for (var x = 0; x < 5; x++) Assert.Equal(x % 2 == 0 ? 1 : 0, result.Simulated.Values[0, 4, 2 * x], 10);
    }

    [Fact]
    public void SourceAtTheOuterFieldRetainsBothHalvesWithoutChangingThePrescription()
    {
        var optic = Cone(); var source = new double[1, 5, 5];
        for (var y = 0; y < 5; y++) for (var x = 0; x < 5; x++) source[0, y, x] = 1;
        var config = new ImageSimulationConfig
        {
            ImageWidth = 5,
            ImageHeight = 5,
            Padding = 0,
            NumRays = 5,
            PsfSize = 8,
            PsfGridRows = 1,
            PsfGridColumns = 1,
            Components = 1,
            WavelengthsMicrometers = [.55],
            FieldHeight = 2,
            FieldCenterY = 1,
            UseRelativeIllumination = false,
            AberrationMode = "None",
            OutputWidth = 9,
            OutputHeight = 9,
            PixelSizeMillimeters = .25,
            DistortionGridSize = 3,
            DistortionPolynomialDegree = 1
        };
        var result = ImageSimulationEngine.Simulate(optic, new(source), config);
        Assert.All(result.Simulated.Values.Cast<double>(), v => Assert.Equal(1, v, 10));
        Assert.Null(optic.SequentialRayTracer.RayGenerator.ExtendedSourceFieldRadius);
        Assert.Equal(2, optic.Fields[0].Y);
    }

    [Fact]
    public void AchromaticScalarIlluminationMatchesIndependentBandsWithFewerRealTraces()
    {
        var optic = Cone(); var source = new double[1, 5, 5];
        for (var y = 0; y < 5; y++) for (var x = 0; x < 5; x++) source[0, y, x] = 1;
        var config = Config(waves: ImageSimulationConfig.RgbWavelengthsMicrometers);
        long sharedRays; ImageSimulationResult result;
        using (var rays = SequentialTraceMeasurement.Begin())
        { result = ImageSimulationEngine.Simulate(optic, new(source), config); sharedRays = rays.RayCount; }
        long independentRays = 0;
        for (var channel = 0; channel < 3; channel++)
        {
            using var rays = SequentialTraceMeasurement.Begin();
            var independent = ImageSimulationEngine.Simulate(optic, new(source), Config(waves: [config.WavelengthsMicrometers[channel]]));
            independentRays += rays.RayCount;
            for (var y = 0; y < 5; y++) for (var x = 0; x < 5; x++) Assert.Equal(independent.Simulated.Values[0, y, x], result.Simulated.Values[channel, y, x], 12);
        }
        Assert.True(sharedRays < independentRays * .6, $"shared={sharedRays}, separate={independentRays}");
    }

    [Fact]
    public void SpectralReuseRechecksMaterialsCoatingsAndAbsorptionAfterMutation()
    {
        var optic = Cone(); Assert.True(IlluminationMetrics.HasIdenticalScalarTransport(optic, .606, .465));
        optic.SurfaceGroup.Items[1].MaterialAfter = new CauchyMaterial("dispersive", 1.5, .01, 0);
        Assert.False(IlluminationMetrics.HasIdenticalScalarTransport(optic, .606, .465));
        optic.SurfaceGroup.Items[1].MaterialAfter = new ConstantIndexMaterial("same name", 1.5, 1e-6);
        Assert.False(IlluminationMetrics.HasIdenticalScalarTransport(optic, .606, .465));
        optic.SurfaceGroup.Items[1].MaterialAfter = new AirMaterial();
        optic.SurfaceGroup.Items[1].CoatingModel = new SimpleCoatingModel(.9, .8);
        Assert.False(IlluminationMetrics.HasIdenticalScalarTransport(optic, .606, .465));
    }

    [Fact]
    public void ImageProgressReportsCompletedPhasesAndCancellationRestoresTheObserver()
    {
        var updates = new List<ComputationProgressUpdate>();
        var optic = Cone(); var source = new double[1, 5, 5]; source[0, 2, 2] = 1;
        using (var observer = ComputationProgress.Push(new InlineProgress(p => updates.Add(p))))
            ImageSimulationEngine.Simulate(optic, new(source), Config(mode: "Geometric"));
        foreach (var phase in new[] { ComputationStage.Illumination, ComputationStage.PointSpreadFunctions, ComputationStage.Convolution, ComputationStage.Distortion })
            Assert.Contains(updates, p => p.Stage == phase && p.Total > 0 && p.Completed == p.Total);
        Assert.All(updates.Where(p => p.Total > 0), p => Assert.InRange(p.Completed, 0, p.Total));
        using var cts = new CancellationTokenSource();
        using var cancel = ComputationCancellation.Push(cts.Token);
        using var progress = ComputationProgress.Push(new InlineProgress(p => { if (p.Stage == ComputationStage.Illumination && p.Completed > 0) cts.Cancel(); }));
        Assert.ThrowsAny<OperationCanceledException>(() => ImageSimulationEngine.Simulate(optic, new(source), Config()));
    }

    private sealed class InlineProgress(Action<ComputationProgressUpdate> action) : IProgress<ComputationProgressUpdate>
    { public void Report(ComputationProgressUpdate value) => action(value); }
    private static ImageSimulationConfig Config(bool illumination = true, int output = 0, double pitch = 0, IReadOnlyList<double>? waves = null, string mode = "None") => new()
    {
        ImageWidth = 5,
        ImageHeight = 5,
        Padding = 0,
        NumRays = 5,
        PsfSize = 8,
        PsfGridRows = 1,
        PsfGridColumns = 1,
        Components = 1,
        WavelengthsMicrometers = waves ?? [.55],
        FieldHeight = 2,
        AberrationMode = mode,
        DistortionGridSize = 3,
        DistortionPolynomialDegree = 1,
        UseRelativeIllumination = illumination,
        OutputWidth = output,
        OutputHeight = output,
        PixelSizeMillimeters = pitch
    };
    private static Optic Cone()
    {
        var optic = new Optic { FieldDefinition = FieldDefinitionKind.ObjectHeight };
        optic.Aperture.Value = 2; optic.Fields.Add(new FieldPoint { Y = 2 });
        optic.Wavelengths.Add(new Wavelength { Nanometers = 550, IsPrimary = true });
        optic.SurfaceGroup.Replace([new OpticalSurface { Thickness = 10 }, new OpticalSurface { IsStop = true, SemiDiameter = 1, Thickness = 10 }, new OpticalSurface()]);
        return optic;
    }
}
