using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public enum ImageSimulationSourcePattern
{
    ColorChart,
    ResolutionTarget,
    DistortionGrid,
    SiemensStar
}

public sealed class ImageSimulationConfig
{
    public ImageSimulationSourcePattern SourcePattern { get; init; } = ImageSimulationSourcePattern.ColorChart;
    public string SourceFile { get; init; } = string.Empty;
    public int PreviewReduction { get; init; } = 1;

    public RgbImage? SourceImage { get; init; }


    public string SourceMode { get; init; } = "Built-in";

    public double FieldHeight { get; init; }

    public int Oversampling { get; init; } = 1;

    public string SourceFlip { get; init; } = "None";

    public int SourceRotationDegrees { get; init; }

    public string ImageFlip { get; init; } = "None";

    public bool UseRelativeIllumination { get; init; } = true;

    public string AberrationMode { get; init; } = "Diffraction";

    public double SpatialCoherence { get; init; } = 0.5;

    public SpatialCoherenceFunction CoherenceFunction { get; init; } = SpatialCoherenceFunction.Uniform;

    public double CoherenceAlphaMillimeters { get; init; } = .001;

    public SpatialCoherenceMethod CoherenceMethod { get; init; } = SpatialCoherenceMethod.ExactSourcePairs;

    public double CoherenceFraction { get; init; } = .98;

    public int CoherenceSampling { get; init; } = 64;

    /// <summary>Zero keeps explicit support. Positive values select an even finite PSF window from
    /// the complete Fourier-conjugate intensity; PsfSize remains its maximum allowed size.</summary>
    public double PsfEnergyFraction { get; init; }

    /// <summary>Full active source width in image space, before oversampling and guard pixels; zero selects the existing pitch/field controls.</summary>
    public double FileSizeMillimeters { get; init; }

    public bool NormalizeImagePeak { get; init; }

    // Image Simulation displays one RGB exposure matched to the source bitmap.
    public bool MatchSourcePeakForDisplay { get; init; }

    /// <summary>Optional object phase in radians, in the original source orientation; one or source-matched channels.</summary>
    public double[,,]? SourcePhaseRadians { get; init; }

    public string Reference { get; init; } = "chief";

    public string DisplayAs { get; init; } = "Both";

    public double FieldCenterX { get; init; }

    public double FieldCenterY { get; init; }

    public int ImageWidth { get; init; } = 64;

    public int ImageHeight { get; init; } = 48;

    public int OutputWidth { get; init; }

    public int OutputHeight { get; init; }

    public double PixelSizeMillimeters { get; init; }

    public double PixelSizeDirectionCosines { get; init; }

    public bool UsePolarization { get; init; }

    public Func<string, SurfaceCoatingResponse>? ResolveCoating { get; init; }

    public bool ApplyFixedApertures { get; init; } = true;

    public bool CompressFrame { get; init; }

    public string OutputFile { get; init; } = string.Empty;

    public IReadOnlyList<double> WavelengthsMicrometers { get; init; } = RgbWavelengthsMicrometers;

    // Effective preset wavelengths from a dispersive RGB/explicit-triplet
    // null test. User-specified spectral lines keep their original precision.
    public static IReadOnlyList<double> RgbWavelengthsMicrometers { get; } =
        Array.AsReadOnly(new[] { 0.606, 0.535, 0.4653 });

    public int PsfGridRows { get; init; } = 3;

    public int PsfGridColumns { get; init; } = 3;

    public int PsfSize { get; init; } = 32;

    public int NumRays { get; init; } = 16;

    /// <summary>Rank of the independent EigenPSF diagnostic; formal image synthesis retains the complete PSF grid.</summary>
    public int Components { get; init; } = 3;

    public int Padding { get; init; } = 16;

    public int DistortionGridSize { get; init; } = 9;

    public int DistortionPolynomialDegree { get; init; } = 5;
}

public sealed record RgbImage(double[,,] Values)
{
    public int Channels => Values.GetLength(0);

    public int Height => Values.GetLength(1);

    public int Width => Values.GetLength(2);

    public double this[int channel, int row, int column] => Values[channel, row, column];
}

public sealed record PsfBasisResult(
    double[][,] EigenPsfs,
    double[,,] CoefficientGrid,
    double[,] MeanPsf,
    int GridRows,
    int GridColumns,
    IReadOnlyList<string>? EffectiveModes = null,
    int GeometricFallbackCount = 0);

public sealed record ImageSimulationResult(
    RgbImage Source,
    RgbImage Simulated,
    ImageSimulationConfig Config,
    double MeanAbsoluteChange,
    double MaximumValue,
    string EffectiveAberrationMode = "Diffraction",
    int GeometricFallbackCount = 0,
    int PsfIntensityCorrectionCount = 0,
    double MaximumPsfNegativeMass = 0,
    CoherentImagingDiagnostics? CoherentImaging = null)
{
    public double DetectorPixelPitch { get; init; }
}

public static partial class ImageSimulationEngine
{
    internal const string AfocalImageReason = "This analysis requires a finite image plane and length-based sampling. Use Image Simulation for a direction-cosine detector in afocal image space.";

    internal static AnalysisData AfocalNotApplicable(string name) =>
        FocalImageDomain.NotApplicable(name, AfocalImageReason, "AfocalAngularImageMappingNotImplemented");

    private static double ConfiguredPitch(Optic optic, ImageSimulationConfig config)
    {
        if (!double.IsFinite(config.PixelSizeDirectionCosines) || config.PixelSizeDirectionCosines < 0
            || !double.IsFinite(config.PixelSizeMillimeters) || config.PixelSizeMillimeters < 0)
            throw new ArgumentOutOfRangeException(nameof(config), "Pixel pitch must be finite and nonnegative.");
        if (optic.ImageSpaceAfocal && (config.PixelSizeMillimeters > 0 || config.FileSizeMillimeters > 0
            || NormalizeAberrationMode(config.AberrationMode) == "Partially Coherent"))
            throw new AnalysisDataUnavailableException("Image Simulation", "Afocal imaging requires a direction-cosine detector and an angular PSF.");
        if (!optic.ImageSpaceAfocal && config.PixelSizeDirectionCosines > 0)
            throw new AnalysisDataUnavailableException("Image Simulation", "A finite image requires a length-based detector pitch.");
        return optic.ImageSpaceAfocal ? config.PixelSizeDirectionCosines : config.PixelSizeMillimeters;
    }

    public static RgbImage CreateSourceImage(
        ImageSimulationSourcePattern pattern,
        int width = 96,
        int height = 64)
    {
        AnalysisResourceLimits.ValidateSimulationDimensions(width, height, "Built-in source image");
        return pattern switch
        {
            ImageSimulationSourcePattern.ResolutionTarget => CreateResolutionTarget(width, height),
            ImageSimulationSourcePattern.DistortionGrid => CreateDistortionGrid(width, height),
            ImageSimulationSourcePattern.SiemensStar => CreateSiemensStar(width, height),
            _ => CreateTestChart(width, height)
        };
    }

    public static ImageSimulationResult Simulate(Optic optic, RgbImage source, ImageSimulationConfig? config = null)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        config ??= new ImageSimulationConfig();
        AnalysisResourceLimits.ValidateImageSimulation(source, config, optic.ImageSpaceAfocal);
        var configuredPitch = ConfiguredPitch(optic, config);
        if (config.UseRelativeIllumination && !optic.ImageSpaceAfocal) IlluminationMetrics.RequireRelativeIllumination(optic);
        var partialCoherence = NormalizeAberrationMode(config.AberrationMode) == "Partially Coherent";
        var dimensions = AnalysisResourceLimits.ResolveImageSimulationDimensions(source.Width, source.Height, config);

        if (config.WavelengthsMicrometers.Count == 0)
        {
            throw new ArgumentException("At least one wavelength is required.", nameof(config));
        }

        var workingOptic = PrepareOptic(optic, config, source.Width, source.Height);
        var fieldCenter = SamplingFieldCenter(workingOptic, config);
        var orientedSource = TransformImage(
            source.Values,
            config.SourceFlip,
            config.SourceRotationDegrees);
        var oversampled = NearestNeighborOversample(orientedSource, config.Oversampling);
        var prepared = ZeroPad(oversampled, config.Padding);
        var sourcePhase = partialCoherence && config.SourcePhaseRadians is not null
            ? NearestNeighborOversample(TransformImage(config.SourcePhaseRadians,
                config.SourceFlip, config.SourceRotationDegrees), config.Oversampling)
            : null;
        var (halfFieldX, halfFieldY) = ResolveNormalizedFieldExtent(
            workingOptic,
            config.FieldHeight,
            oversampled.GetLength(2),
            oversampled.GetLength(1));
        var referenceWavelength = ResolveReferenceWavelength(workingOptic, config);
        var pixelPitch = partialCoherence && config.FileSizeMillimeters > 0
            ? config.FileSizeMillimeters / oversampled.GetLength(2)
            : partialCoherence && config.PixelSizeMillimeters > 0
            ? config.PixelSizeMillimeters
            : EstimateDetectorPixelPitch(
                workingOptic,
                referenceWavelength,
                halfFieldX,
                halfFieldY,
                oversampled.GetLength(2),
                oversampled.GetLength(1),
                fieldCenter.X,
                fieldCenter.Y);
        var detectorPitch = configuredPitch > 0 ? configuredPitch : pixelPitch;
        var detectorHeight = partialCoherence && !optic.ImageSpaceAfocal ? prepared.GetLength(1) : dimensions.OutputHeight;
        var detectorWidth = partialCoherence && !optic.ImageSpaceAfocal ? prepared.GetLength(2) : dimensions.OutputWidth;
        var output = new double[config.WavelengthsMicrometers.Count, detectorHeight, detectorWidth];
        var weights = config.UsePolarization || optic.ImageSpaceAfocal
            ? config.WavelengthsMicrometers.Select(wave => ImageIlluminationGrid(workingOptic,
                ResolveWavelength(workingOptic, wave), halfFieldX, halfFieldY, optic.ImageSpaceAfocal ? config.NumRays : Math.Clamp(config.NumRays, 5, 33),
                fieldCenter.X, fieldCenter.Y, config.UsePolarization, config.UseRelativeIllumination, config.PsfGridRows, config.PsfGridColumns)).ToArray() : null;
        // A single exposure preserves relative spectral transmission, including a completely dark band.
        var exposure = weights?.Max(grid => grid.Cast<double>().Max()) ?? 1;
        var effectiveModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fallbackCount = 0;
        var correctionCount = 0;
        var maximumNegativeMass = 0.0;
        var minimumCapturedFraction = 1.0;
        var coherentFourierGrid = 0;
        var coherentWindows = new List<CoherentKernelWindow>();
        var illuminationGrids = new List<(double Wave, double[,] Grid)>();
        void ApplyScalarIllumination(double[,] values, Wavelength wave)
        {
            var grid = illuminationGrids.FirstOrDefault(item => item.Wave == wave.Micrometers
                || IlluminationMetrics.HasIdenticalScalarTransport(workingOptic, item.Wave, wave.Micrometers)).Grid;
            if (grid is null)
            {
                grid = ImageIlluminationGrid(workingOptic, wave, halfFieldX, halfFieldY,
                    Math.Clamp(config.NumRays, 5, 33), fieldCenter.X, fieldCenter.Y, false, true);
                illuminationGrids.Add((wave.Micrometers, grid));
            }
            ApplyIlluminationGrid(values, grid, grid.Cast<double>().Max(), optic.ImageSpaceAfocal);
        }
        for (var channel = 0; channel < config.WavelengthsMicrometers.Count; channel++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var wavelength = ResolveWavelength(workingOptic, config.WavelengthsMicrometers[channel]);
            var fieldWeights = weights?[channel];
            if (fieldWeights is not null && !fieldWeights.Cast<double>().Any(power => power > 0))
                continue;
            if (partialCoherence)
            {
                var kernel = DiffractionEngine.ComputeCoherentImageKernel(workingOptic,
                    (fieldCenter.X, fieldCenter.Y), wavelength, config.NumRays, config.PsfSize, pixelPitch,
                    fourierConjugateSampling: config.CoherenceFunction != SpatialCoherenceFunction.Uniform,
                    energyWindowFraction: config.PsfEnergyFraction);
                var coherenceSampling = config.CoherenceMethod == SpatialCoherenceMethod.FourierModes
                    ? MutualIntensityEngine.ResolveSpatialCoherenceSampling(config.CoherenceSampling, kernel.Values.GetLength(1), kernel.Values.GetLength(0)) : config.CoherenceSampling;
                coherentWindows.Add(new CoherentKernelWindow(wavelength.Micrometers, kernel.Values.GetLength(0),
                    kernel.EnergyWindowFraction, kernel.SelectionCapturedPowerFraction, kernel.CapturedPowerFraction,
                    config.CoherenceMethod == SpatialCoherenceMethod.FourierModes ? coherenceSampling : 0,
                    kernel.MaximumIntensityPixelPitchMillimeters));
                var intensity = SliceChannel(oversampled, Math.Min(channel, source.Channels - 1));
                if (fieldWeights is not null)
                    ApplyIlluminationGrid(intensity, fieldWeights, exposure, optic.ImageSpaceAfocal);
                else if (config.UseRelativeIllumination)
                    ApplyScalarIllumination(intensity, wavelength);
                var phase = sourcePhase is null ? null
                    : PadChannel(SliceChannel(sourcePhase, Math.Min(channel, sourcePhase.GetLength(0) - 1)), config.Padding);
                var paddedIntensity = PadChannel(intensity, config.Padding);
                var image = config.CoherenceFunction == SpatialCoherenceFunction.Uniform
                    ? MutualIntensityEngine.PropagateUniformCoherence(paddedIntensity, kernel.Values, config.SpatialCoherence, phase)
                    : MutualIntensityEngine.PropagateSpatialCoherence(paddedIntensity, kernel.Values,
                        config.CoherenceFunction, config.CoherenceAlphaMillimeters, pixelPitch, phase,
                        config.CoherenceMethod, config.CoherenceFraction, coherenceSampling);
                if (config.NormalizeImagePeak)
                {
                    var peak = image.Cast<double>().Max();
                    if (peak > 0) for (var y = 0; y < image.GetLength(0); y++)
                        for (var x = 0; x < image.GetLength(1); x++) image[y, x] /= peak;
                }
                CopyChannel(output, channel, image);
                effectiveModes.Add("Partially Coherent (Scalar Isoplanatic)");
                minimumCapturedFraction = Math.Min(minimumCapturedFraction, kernel.CapturedPowerFraction);
                coherentFourierGrid = Math.Max(coherentFourierGrid, kernel.FourierGridSize);
                continue;
            }
            var sourceChannel = SliceChannel(oversampled, Math.Min(channel, source.Channels - 1));
            if (fieldWeights is not null)
                ApplyIlluminationGrid(sourceChannel, fieldWeights, exposure, optic.ImageSpaceAfocal);
            else if (config.UseRelativeIllumination)
            {
                ApplyScalarIllumination(sourceChannel, wavelength);
            }

            var blurred = PadChannel(sourceChannel, config.Padding);
            double[,]? concentration = null;
            // Geometric PSFs are already integrated in angular bins when
            // the detector and the convolution share the same lattice.
            var matchedBins = optic.ImageSpaceAfocal && NormalizeAberrationMode(config.AberrationMode) == "Geometric"
                && detectorPitch == pixelPitch && detectorWidth == blurred.GetLength(1) && detectorHeight == blurred.GetLength(0)
                && detectorWidth > 1 && detectorHeight > 1;
            if (string.Equals(config.AberrationMode, "None", StringComparison.OrdinalIgnoreCase))
            {
                // The normalized delta PSF is the identity at every field and wavelength.
                effectiveModes.Add("None");
            }
            else
            {
                ComputationProgress.Report(ComputationStage.Computing);
                var sampled = SamplePsfGrid(
                    workingOptic,
                    wavelength,
                    config,
                    halfFieldX,
                    halfFieldY,
                    pixelPitch,
                    fieldWeights);
                foreach (var mode in sampled.Modes)
                {
                    effectiveModes.Add(mode);
                }

                fallbackCount += sampled.Fallbacks;
                var convolution = ConvolveSampledPsfGrid(blurred, sampled.Samples,
                    config.PsfGridRows, config.PsfGridColumns, config.PsfSize, config.Padding,
                    angularRaster: optic.ImageSpaceAfocal, fieldsAtEdges: optic.ImageSpaceAfocal, includeHalo: matchedBins);
                blurred = convolution.Values;
                if (matchedBins)
                    concentration = PsfConcentration(sampled.Samples, config.PsfGridRows, config.PsfGridColumns);
                correctionCount += convolution.CorrectedKernelCount;
                maximumNegativeMass = Math.Max(maximumNegativeMass, convolution.MaximumNegativeMass);
            }
            var distortionGrid = GenerateDistortionGrid(
                workingOptic,
                wavelength,
                prepared.GetLength(1),
                prepared.GetLength(2),
                config.DistortionGridSize,
                config.DistortionPolynomialDegree,
                halfFieldX,
                halfFieldY,
                referenceWavelength,
                fieldCenter.X,
                fieldCenter.Y,
                config.Padding, detectorPitch, detectorWidth, detectorHeight);
            var warped = WarpImage(blurred, distortionGrid, optic.ImageSpaceAfocal,
                matchedBins ? config.PsfSize : 0, hasHalo: matchedBins,
                concentration: concentration, padding: config.Padding);
            CopyChannel(output, channel, warped);
        }

        for (var channel = 0; channel < output.GetLength(0); channel++)
        {
            for (var row = 0; row < output.GetLength(1); row++)
            {
                for (var column = 0; column < output.GetLength(2); column++)
                {
                    if (!double.IsFinite(output[channel, row, column]) || output[channel, row, column] < 0)
                        throw new AnalysisDataUnavailableException("Image Simulation",
                            "the intensity image must remain finite and nonnegative");
                }
            }
        }

        var effectiveMode = effectiveModes.Count == 0
            ? NormalizeAberrationMode(config.AberrationMode)
            : string.Join(" + ", effectiveModes.OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
        var orientedOutput = TransformImage(output, config.ImageFlip, 0);
        var outputWidth = dimensions.OutputWidth;
        var outputHeight = dimensions.OutputHeight;
        var displayedSource = ResizeRgb(prepared, outputHeight, outputWidth);
        var displayedOutput = partialCoherence && !optic.ImageSpaceAfocal
            ? ResizeRgb(orientedOutput, outputHeight, outputWidth) : orientedOutput;
        // Extended-scene display uses one exposure across the color channels.
        if (optic.ImageSpaceAfocal || config.MatchSourcePeakForDisplay)
        {
            var peak = displayedOutput.Cast<double>().Max();
            if (peak > 0)
            {
                var gain = source.Values.Cast<double>().Max() / peak;
                for (var c = 0; c < displayedOutput.GetLength(0); c++)
                    for (var y = 0; y < outputHeight; y++)
                        for (var x = 0; x < outputWidth; x++) displayedOutput[c, y, x] *= gain;
            }
        }
        var maximum = 0.0;
        var totalChange = 0.0;
        for (var channel = 0; channel < displayedOutput.GetLength(0); channel++)
            for (var row = 0; row < outputHeight; row++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                for (var column = 0; column < outputWidth; column++)
                {
                    var value = displayedOutput[channel, row, column];
                    maximum = Math.Max(maximum, value);
                    totalChange += Math.Abs(value - displayedSource[Math.Min(channel, displayedSource.GetLength(0) - 1), row, column]);
                }
            }
        return new ImageSimulationResult(
            new RgbImage(displayedSource),
            new RgbImage(displayedOutput),
            config,
            totalChange / displayedOutput.Length,
            maximum,
            effectiveMode,
            fallbackCount,
            correctionCount,
            maximumNegativeMass,
            partialCoherence ? new CoherentImagingDiagnostics(config.SpatialCoherence, coherentFourierGrid,
                pixelPitch, minimumCapturedFraction, sourcePhase is null ? "Zero object phase" : "Supplied object phase in radians")
            {
                Function = config.CoherenceFunction,
                AlphaMillimeters = config.CoherenceAlphaMillimeters,
                Method = config.CoherenceMethod,
                Fraction = config.CoherenceFraction,
                CoherenceSampling = config.CoherenceSampling,
                PsfEnergyFraction = config.PsfEnergyFraction,
                KernelWindows = coherentWindows.ToArray(),
                FileSizeMillimeters = config.FileSizeMillimeters,
                NormalizedImagePeak = config.NormalizeImagePeak
            } : null)
        { DetectorPixelPitch = detectorPitch };
    }

    // The original strokes and bar periods were designed for at least 16
    // pixels on each axis. Reduce the markings, never the requested field.
    // A crosshair narrower than a pixel is omitted on the smallest charts.
    private static (double Scale, int Crosshair) ChartFeatures(int width, int height)
    {
        double scale = Math.Min(1, Math.Min(width, height) / 16d);
        return (scale, (int)Math.Floor(1.5 * scale - .5));
    }

    public static RgbImage CreateTestChart(int width = 96, int height = 64)
    {
        AnalysisResourceLimits.ValidateSimulationDimensions(width, height, "Test chart");
        var (scale, crosshair) = ChartFeatures(width, height);
        var period = Math.Max(1, (int)Math.Round(4 * scale));
        var values = new double[3, height, width];
        var patches = new[]
        {
            (0.85, 0.12, 0.10), (0.12, 0.62, 0.22), (0.10, 0.30, 0.88),
            (0.95, 0.72, 0.10), (0.72, 0.16, 0.78), (0.08, 0.72, 0.78)
        };
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var checker = ((row / period) + (column / period)) % 2 == 0 ? 0.08 : 0.92;
                var color = row < height / 2
                    ? patches[Math.Min(patches.Length - 1, column * patches.Length / width)]
                    : (checker, checker, checker);
                values[0, row, column] = color.Item1;
                values[1, row, column] = color.Item2;
                values[2, row, column] = color.Item3;
            }
        }

        var centerX = width / 2;
        var centerY = height * 3 / 4;
        var radius = Math.Min(width, height) / 7.0;
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var distance = Math.Sqrt(((column - centerX) * (column - centerX)) + ((row - centerY) * (row - centerY)));
                if (Math.Abs(distance - radius) <= 1.2 * scale
                    || Math.Abs(column - centerX) <= crosshair || Math.Abs(row - centerY) <= crosshair)
                {
                    values[0, row, column] = 1;
                    values[1, row, column] = 1;
                    values[2, row, column] = 1;
                }
            }
        }

        return new RgbImage(values);
    }

    public static RgbImage CreateResolutionTarget(int width = 96, int height = 64)
    {
        AnalysisResourceLimits.ValidateSimulationDimensions(width, height, "Resolution target");
        var (scale, crosshair) = ChartFeatures(width, height);
        Span<int> periods = stackalloc int[4];
        for (var band = 0; band < periods.Length; band++)
            periods[band] = Math.Max(1, (int)Math.Round((8 - band * 2) * scale));
        var values = new double[3, height, width];
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var band = Math.Min(3, column * 4 / width);
                var period = periods[band];
                var verticalBars = ((column / period) % 2) == 0;
                var horizontalBars = ((row / period) % 2) == 0;
                var value = row < height / 2
                    ? verticalBars ? 0.06 : 0.94
                    : horizontalBars ? 0.06 : 0.94;
                if (Math.Abs(column - (width / 2)) <= crosshair || Math.Abs(row - (height / 2)) <= crosshair)
                {
                    value = 0.5;
                }

                SetRgb(values, row, column, value, value, value);
            }
        }

        return new RgbImage(values);
    }

    public static RgbImage CreateDistortionGrid(int width = 96, int height = 64)
    {
        AnalysisResourceLimits.ValidateSimulationDimensions(width, height, "Distortion grid");
        var (scale, crosshair) = ChartFeatures(width, height);
        var values = new double[3, height, width];
        var spacing = Math.Max(Math.Max(2, (int)Math.Round(4 * scale)), Math.Min(width, height) / 8);
        var thickness = Math.Max(1, (int)Math.Round(2 * scale));
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var onGrid = row % spacing < thickness || column % spacing < thickness;
                var value = onGrid ? 0.05 : 0.96;
                var centerLine = Math.Abs(column - (width / 2)) <= crosshair || Math.Abs(row - (height / 2)) <= crosshair;
                SetRgb(
                    values,
                    row,
                    column,
                    centerLine ? 0.82 : value,
                    centerLine ? 0.12 : value,
                    centerLine ? 0.10 : value);
            }
        }

        return new RgbImage(values);
    }

    public static RgbImage CreateSiemensStar(int width = 96, int height = 64)
    {
        AnalysisResourceLimits.ValidateSimulationDimensions(width, height, "Siemens star");
        var (scale, _) = ChartFeatures(width, height);
        var values = new double[3, height, width];
        var centerX = (width - 1) / 2.0;
        var centerY = (height - 1) / 2.0;
        var radius = Math.Min(width, height) * 0.44;
        var sectorPairs = Math.Max(1, (int)Math.Round(18 * scale));
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var dx = column - centerX;
                var dy = row - centerY;
                var distance = Math.Sqrt((dx * dx) + (dy * dy));
                var angle = Math.Atan2(dy, dx);
                var value = distance <= radius
                    ? Math.Sin(angle * sectorPairs) >= 0 ? 0.04 : 0.96
                    : 0.82;
                if (Math.Abs(distance - radius) <= scale)
                {
                    value = 0.35;
                }

                SetRgb(values, row, column, value, value, value);
            }
        }

        return new RgbImage(values);
    }

    private static void SetRgb(double[,,] values, int row, int column, double red, double green, double blue)
    {
        values[0, row, column] = red;
        values[1, row, column] = green;
        values[2, row, column] = blue;
    }

    public static PsfBasisResult GenerateBasis(Optic optic, Wavelength wavelength, ImageSimulationConfig config)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        AnalysisResourceLimits.ValidatePsfConfiguration(config);
        if (optic.ImageSpaceAfocal) AnalysisResourceLimits.ValidateAngularPupilWork(config, 1);
        int sourceWidth = config.SourceImage?.Width ?? Math.Max(1, config.ImageWidth);
        int sourceHeight = config.SourceImage?.Height ?? Math.Max(1, config.ImageHeight);
        var dimensions = AnalysisResourceLimits.ResolveImageSimulationDimensions(sourceWidth, sourceHeight, config);
        int activeWidth = dimensions.PreparedWidth - 2 * config.Padding;
        int activeHeight = dimensions.PreparedHeight - 2 * config.Padding;
        var configuredPitch = ConfiguredPitch(optic, config);
        optic = PrepareOptic(optic, config, sourceWidth, sourceHeight, convertRealImageFields: false);
        var fieldCenter = SamplingFieldCenter(optic, config);
        var (halfFieldX, halfFieldY) = ResolveNormalizedFieldExtent(optic, config.FieldHeight, activeWidth, activeHeight);
        var pixelPitch = configuredPitch > 0
            ? configuredPitch
            : EstimateDetectorPixelPitch(
                optic,
                wavelength,
                halfFieldX,
                halfFieldY,
                activeWidth,
                activeHeight,
                fieldCenter.X,
                fieldCenter.Y);
        return GenerateBasis(optic, wavelength, config, halfFieldX, halfFieldY, pixelPitch);
    }

    private static Optic PrepareOptic(Optic optic, ImageSimulationConfig config, int width, int height, bool convertRealImageFields = true)
    {
        ArgumentNullException.ThrowIfNull(optic);
        var radius = FieldCoordinates.MaximumRadius(optic.Fields);
        var samplingRadius = radius;
        if (optic.ImageSpaceAfocal || config.FieldHeight > 0)
        {
            if (Math.Abs(config.SourceRotationDegrees % 180) == 90) (width, height) = (height, width);
            var halfHeight = config.FieldHeight > 0 ? config.FieldHeight / 2 : radius;
            if (halfHeight <= 0)
                throw new AnalysisDataUnavailableException("Image Simulation", "An on-axis-only prescription requires a positive source field height.");
            samplingRadius = Math.Max(radius, Math.Max(Math.Abs(config.FieldCenterX) * radius + halfHeight * width / height,
                Math.Abs(config.FieldCenterY) * radius + halfHeight));
        }
        var needsFieldScale = samplingRadius > radius;
        if (!needsFieldScale && !config.UsePolarization && config.ApplyFixedApertures && (!convertRealImageFields || optic.FieldDefinition != FieldDefinitionKind.RealImageHeight))
            return optic;

        // Keep runtime catalogs/backends, but never share trace cache entries with a changed analysis optic.
        var working = optic.CreateMeritEvaluationCopy();
        if (needsFieldScale) working.SequentialRayTracer.RayGenerator.ExtendedSourceFieldRadius = samplingRadius;
        if (config.UsePolarization)
        {
            var responses = new Dictionary<int, SurfaceCoatingResponse>();
            var designs = new Dictionary<string, SurfaceCoatingResponse>(StringComparer.OrdinalIgnoreCase);
            foreach (var surface in working.SurfaceGroup.Items.Skip(1).SkipLast(1))
            {
                if (surface.CoatingModel is not OpticalSystemDesign.Core.Coatings.NoneCoatingModel
                    || surface.ReferencedCoating is not { } name) continue;
                if (!designs.TryGetValue(name, out var response))
                    designs[name] = response = config.ResolveCoating?.Invoke(name)
                        ?? throw new AnalysisDataUnavailableException("Image Simulation", $"缺少表面 {surface.Number} 的镀膜设计 {name}。");
                responses.Add(surface.Number, response);
            }
            working.SequentialRayTracer.ImageSimulationCoatings = responses;
        }
        if (convertRealImageFields && working.FieldDefinition == FieldDefinitionKind.RealImageHeight)
            working.FieldDefinition = FieldDefinitionKind.ParaxialImageHeight;
        if (!config.ApplyFixedApertures)
        {
            foreach (var surface in working.SurfaceGroup.Items.Where(surface => !surface.IsStop))
                surface.PhysicalAperture = null;
        }
        return working;
    }

    private static (double[,] Samples, string[] Modes, int Fallbacks) SamplePsfGrid(
        Optic optic,
        Wavelength wavelength,
        ImageSimulationConfig config,
        double halfFieldX,
        double halfFieldY,
        double pixelPitch, double[,]? fieldWeights = null)
    {
        var rows = config.PsfGridRows;
        var columns = config.PsfGridColumns;
        var psfCount = rows * columns;
        using var progress = ComputationProgress.BeginPhase(ComputationStage.PointSpreadFunctions, psfCount);
        var featureCount = config.PsfSize * config.PsfSize;
        var psfs = new double[psfCount, featureCount];
        var effectiveModes = new string[psfCount];
        var fallbackCount = 0;
        var sample = 0;
        var fieldCenter = SamplingFieldCenter(optic, config);
        for (var row = 0; row < rows; row++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var minimumY = Math.Max(-1, fieldCenter.Y - halfFieldY);
            var maximumY = Math.Min(1, fieldCenter.Y + halfFieldY);
            var hy = rows == 1
                ? (minimumY + maximumY) / 2
                : maximumY + ((minimumY - maximumY) * row / (rows - 1));
            for (var column = 0; column < columns; column++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var minimumX = Math.Max(-1, fieldCenter.X - halfFieldX);
                var maximumX = Math.Min(1, fieldCenter.X + halfFieldX);
                var hx = columns == 1
                    ? (minimumX + maximumX) / 2
                    : minimumX + ((maximumX - minimumX) * column / (columns - 1));
                var requestedMode = NormalizeAberrationMode(config.AberrationMode);
                if (requestedMode == "Partially Coherent")
                    throw new AnalysisDataUnavailableException("EigenPSF Basis", "an intensity-only PCA basis cannot represent a complex coherent response; use image simulation's mutual-intensity path");
                if (fieldWeights is not null && fieldWeights[row, column] <= 0)
                {
                    // No energy is assigned to this field. Keep a normalized kernel for interpolation.
                    var center = (config.PsfSize - 1) / 2;
                    psfs[sample, center * config.PsfSize + PsfCenterColumn(config.PsfSize, optic.ImageSpaceAfocal)] = 1;
                    effectiveModes[sample++] = requestedMode;
                    progress.CompleteOne();
                    continue;
                }
                (double[,] Psf, double RmsRadius)? geometric = requestedMode is "Geometric" or "Diffraction"
                    ? ComputeGeometricPsf(
                        optic,
                        (hx, hy),
                        wavelength,
                        config.NumRays,
                        config.PsfSize,
                        pixelPitch,
                        config.Reference,
                        config.UsePolarization)
                    : null;
                var actualMode = requestedMode;
                double[,] values;
                if (requestedMode == "None")
                {
                    values = DeltaPsf(config.PsfSize, optic.ImageSpaceAfocal);
                }
                else if (requestedMode == "Geometric")
                {
                    values = geometric!.Value.Psf;
                }
                else if (NeedsGeometricPsf(optic, wavelength, (hx, hy), geometric!.Value.RmsRadius, config.UsePolarization))
                {
                    values = geometric.Value.Psf;
                    actualMode = "Geometric";
                    fallbackCount++;
                }
                else
                {
                    try
                    {
                        (double X, double Y)? imageCenterOffset = string.Equals(config.Reference, "centroid", StringComparison.OrdinalIgnoreCase)
                            ? DiffractionEngine.HuygensGeometricCenterOffset(optic, (hx, hy), [wavelength],
                                wavelength, Math.Max(2, config.NumRays), optic.RayAimingEnabled)
                            : null;
                        // The physical grid has increasing +Y and zero at size/2.
                        // An odd grid includes both edges of an even detector
                        // window without changing the physical footprint/reference.
                        var physicalSize = config.PsfSize | 1;
                        var physical = DiffractionEngine.ComputeHuygensPsf(
                            optic,
                            (hx, hy),
                            wavelength,
                            Math.Max(2, config.NumRays),
                            physicalSize,
                            optic.ImageSpaceAfocal ? pixelPitch * 1000 : pixelPitch, usePolarization: config.UsePolarization,
                            aimAtStop: optic.RayAimingEnabled, imageCenterOffset: imageCenterOffset).Values;
                        values = new double[config.PsfSize, config.PsfSize];
                        var physicalCenter = physicalSize / 2;
                        var centerRow = (config.PsfSize - 1) / 2;
                        var centerColumn = PsfCenterColumn(config.PsfSize, optic.ImageSpaceAfocal);
                        for (var y = 0; y < config.PsfSize; y++)
                            for (var x = 0; x < config.PsfSize; x++)
                                values[y, x] = physical[physicalCenter + centerRow - y, physicalCenter + x - centerColumn];
                    }
                    catch (Exception exception) when (!config.UsePolarization && (exception is InvalidOperationException
                        or ArgumentException
                        or ArithmeticException))
                    {
                        values = geometric.Value.Psf;
                        actualMode = "Geometric";
                        fallbackCount++;
                    }
                }

                effectiveModes[sample] = actualMode;
                var sum = values.Cast<double>().Where(value => double.IsFinite(value) && value > 0).Sum();
                if (!double.IsFinite(sum) || sum <= 0)
                    throw new AnalysisDataUnavailableException("Image Simulation PSF",
                        FormattableString.Invariant($"no positive PSF power was sampled; enlarge the PSF window or increase pupil sampling (normalized field X={hx:G17}, Y={hy:G17}; wavelength={wavelength.Micrometers:G17} µm)"));
                for (var y = 0; y < config.PsfSize; y++)
                {
                    for (var x = 0; x < config.PsfSize; x++)
                    {
                        var value = double.IsFinite(values[y, x]) ? Math.Max(0, values[y, x]) : 0;
                        psfs[sample, (y * config.PsfSize) + x] = value / sum;
                    }
                }

                sample++;
                progress.CompleteOne();
            }
        }

        return (psfs, effectiveModes, fallbackCount);
    }

    private static bool NeedsGeometricPsf(Optic optic, Wavelength wavelength,
        (double X, double Y) field, double rmsRadius, bool polarized)
    {
        try
        {
            return ShouldFallbackToGeometric(rmsRadius, optic.ImageSpaceAfocal
                ? ImageSpaceAnalysisSupport.AfocalAiryRadiusMilliradians(optic, wavelength) / 1000
                : 1.22 * wavelength.Micrometers * 1e-3
                    * DiffractionEngine.WorkingFNumber(optic, field, wavelength, aimAtStop: optic.RayAimingEnabled));
        }
        catch (Exception exception) when (!polarized && exception is (RayAimingException or InvalidOperationException or ArgumentException or ArithmeticException))
        {
            // The formal geometric PSF was already traced. An unresolved working
            // pupil also prevents a Huygens PSF; use the existing disclosed
            // geometric fallback, including when this prerequisite fails.
            return true;
        }
    }

    private static PsfBasisResult GenerateBasis(
        Optic optic,
        Wavelength wavelength,
        ImageSimulationConfig config,
        double halfFieldX,
        double halfFieldY,
        double pixelPitch, double[,]? fieldWeights = null)
    {
        var (psfs, effectiveModes, fallbackCount) = SamplePsfGrid(optic, wavelength, config, halfFieldX, halfFieldY, pixelPitch, fieldWeights);
        ComputationProgress.Report(ComputationStage.Computing);
        var rows = config.PsfGridRows;
        var columns = config.PsfGridColumns;
        var psfCount = psfs.GetLength(0);
        var featureCount = psfs.GetLength(1);
        int sample;
        var mean = new double[featureCount];
        for (var feature = 0; feature < featureCount; feature++)
        {
            if ((feature & 255) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            for (sample = 0; sample < psfCount; sample++)
            {
                mean[feature] += psfs[sample, feature] / psfCount;
            }

            for (sample = 0; sample < psfCount; sample++)
            {
                psfs[sample, feature] -= mean[feature];
            }
        }

        var gram = new double[psfCount, psfCount];
        for (var left = 0; left < psfCount; left++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var right = left; right < psfCount; right++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var value = 0.0;
                for (var feature = 0; feature < featureCount; feature++)
                {
                    value += psfs[left, feature] * psfs[right, feature];
                }

                gram[left, right] = value;
                gram[right, left] = value;
            }
        }

        var eigen = SymmetricEigen(gram);
        var componentCount = Math.Min(Math.Max(1, config.Components), psfCount);
        var eigenPsfs = new double[componentCount][,];
        var coefficients = new double[componentCount, rows, columns];
        for (var component = 0; component < componentCount; component++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var singular = Math.Sqrt(Math.Max(0, eigen.Values[component]));
            var basis = new double[config.PsfSize, config.PsfSize];
            if (singular > 1e-15)
            {
                for (var feature = 0; feature < featureCount; feature++)
                {
                    var value = 0.0;
                    for (sample = 0; sample < psfCount; sample++)
                    {
                        value += psfs[sample, feature] * eigen.Vectors[sample, component];
                    }

                    basis[feature / config.PsfSize, feature % config.PsfSize] = value / singular;
                }
            }

            for (sample = 0; sample < psfCount; sample++)
            {
                coefficients[component, sample / columns, sample % columns] = eigen.Vectors[sample, component] * singular;
            }

            eigenPsfs[component] = basis;
        }

        var meanPsf = new double[config.PsfSize, config.PsfSize];
        for (var feature = 0; feature < featureCount; feature++)
        {
            meanPsf[feature / config.PsfSize, feature % config.PsfSize] = mean[feature];
        }

        return new PsfBasisResult(
            eigenPsfs,
            coefficients,
            meanPsf,
            rows,
            columns,
            effectiveModes,
            fallbackCount);
    }

    internal static bool ShouldFallbackToGeometric(
        double geometricRmsRadius,
        double airyRadius)
    {
        return !double.IsFinite(geometricRmsRadius)
            || !double.IsFinite(airyRadius)
            || airyRadius <= 0
            || geometricRmsRadius > 20 * airyRadius;
    }

    private static string NormalizeAberrationMode(string mode)
    {
        if (string.Equals(mode, "Partially Coherent", StringComparison.OrdinalIgnoreCase))
            return "Partially Coherent";

        if (string.Equals(mode, "None", StringComparison.OrdinalIgnoreCase))
        {
            return "None";
        }

        if (string.Equals(mode, "Geometric", StringComparison.OrdinalIgnoreCase))
        {
            return "Geometric";
        }

        return "Diffraction";
    }

    private static (double[,] Psf, double RmsRadius) ComputeGeometricPsf(
        Optic optic,
        (double Hx, double Hy) field,
        Wavelength wavelength,
        int sampleParameter,
        int size,
        double pixelPitch,
        string reference,
        bool usePolarization)
    {
        var rays = GeometricPsfRays(optic, field, wavelength, sampleParameter, reference, usePolarization);
        var psf = new double[size, size];
        // Match the discrete delta and same-convolution anchor, including even-sized kernels.
        var center = (size - 1) / 2;
        var centerColumn = PsfCenterColumn(size, optic.ImageSpaceAfocal);
        var totalWeight = 0.0;
        var secondMoment = 0.0;
        foreach (var ray in rays)
        {
            var weight = Math.Max(0, ray.Intensity);
            if (weight <= 0 || !double.IsFinite(ray.X) || !double.IsFinite(ray.Y))
            {
                continue;
            }

            var x = (int)Math.Round(centerColumn + (ray.X / pixelPitch));
            var y = (int)Math.Round(center - (ray.Y / pixelPitch));
            if (x >= 0 && x < size && y >= 0 && y < size)
            {
                psf[y, x] += weight;
            }

            totalWeight += weight;
            secondMoment += weight * ((ray.X * ray.X) + (ray.Y * ray.Y));
        }

        var rms = totalWeight <= 0
            ? double.PositiveInfinity
            : Math.Sqrt(secondMoment / totalWeight);
        return (psf, rms);
    }

    private static IReadOnlyList<SpotRayData> GeometricPsfRays(Optic optic, (double Hx, double Hy) field,
        Wavelength wavelength, int sampleParameter, string reference, bool usePolarization)
    {
        // Integrate the angular geometric PSF on both halves of each pupil axis.
        // For apodized pupils, equal-flux nodes resolve the core of the spot
        // without weighting the same pupil transmission a second time.
        var axisSamples = optic.ImageSpaceAfocal ? checked(2 * sampleParameter) : sampleParameter;
        var uniform = SpotAnalysisEngine.CreatePupilSamples(Math.Max(2, axisSamples), "uniform");
        var equalFlux = optic.ImageSpaceAfocal && optic.Apodization is ZemaxApodization apodization
            ? SpotAnalysisEngine.EqualFluxPupilSamples(optic, apodization, uniform) : null;
        var pupils = equalFlux ?? uniform;
        if (usePolarization)
        {
            var image = optic.SurfaceGroup.Items.Last();
            var descriptor = ImageSpaceAnalysisSupport.CoordinateDescriptor(optic);
            SpotRayData? Trace(RealRay ray)
            {
                var diagnostic = optic.SequentialRayTracer.DiagnoseAperturesForPower(ray,
                    stopAtIncidentImage: true, usePolarization: true);
                if (!diagnostic.InsideAllApertures || diagnostic.UnclippedImage is not { } hit)
                    return null;
                var power = diagnostic.PolarizationWeightedIntensity
                    ?? throw new InvalidOperationException("Missing polarized image power.");
                return ImageSpaceAnalysisSupport.ToImageSpaceRayData(optic, hit, image, descriptor)
                    with
                { Intensity = power };
            }

            var bundle = optic.SequentialRayTracer.RayGenerator.GenerateNormalizedPupilSamples(
                field.Hx, field.Hy, wavelength.Micrometers, pupils, aimAtStop: optic.RayAimingEnabled);
            var rays = new List<SpotRayData>();
            for (var index = 0; index < bundle.Rays.Count; index++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var ray = bundle.Rays[index];
                if (equalFlux is not null) ray = ray with { Intensity = pupils[index].Weight };
                if (Trace(ray) is { Intensity: > 0 } sample && double.IsFinite(sample.Intensity))
                    rays.Add(sample);
            }
            var center = SpotAnalysisEngine.Centroid(rays);
            if (!string.Equals(reference, "centroid", StringComparison.OrdinalIgnoreCase))
            {
                var chief = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(field.Hx, field.Hy,
                    0, 0, wavelength.Micrometers, optic.RayAimingEnabled).Rays.Single();
                if (Trace(chief) is { Intensity: > 0 } point) center = (point.X, point.Y);
            }
            var centered = rays.Select(ray => ray with { X = ray.X - center.X, Y = ray.Y - center.Y }).ToArray();
            return optic.ImageSpaceAfocal ? AngularPsfOffsets(centered, reference) : centered;
        }

        var spot = SpotAnalysisEngine.Generate(
            optic,
            new[] { field },
            new[] { wavelength },
            Math.Max(2, sampleParameter),
            "uniform",
            directionCosines: false,
            reference: string.Equals(reference, "centroid", StringComparison.OrdinalIgnoreCase)
                ? "centroid"
                : "chief",
            aimAtStop: optic.RayAimingEnabled,
            explicitPupilSamples: pupils,
            importanceSampledPupil: equalFlux is not null);
        var offsets = spot.Fields.FirstOrDefault()?.Wavelengths.FirstOrDefault()?.Rays
            ?? Array.Empty<SpotRayData>();
        return optic.ImageSpaceAfocal ? AngularPsfOffsets(offsets, reference) : offsets;
    }

    // A geometric PSF has equal angular pitch on each detector axis. The
    // ordinary afocal spot coordinates are atan2(L,N) and atan2(M,N) in
    // milliradians. Convert their differences to radians before binning.
    // The separate chief-ray warp still locates the PSF on the detector.
    internal static IReadOnlyList<SpotRayData> AngularPsfOffsets(IReadOnlyList<SpotRayData> centered, string reference)
    {
        if (centered.Count == 0) return centered;
        const double scale = ImageSpaceAnalysisSupport.MilliradiansPerRadian;
        var centroid = string.Equals(reference, "centroid", StringComparison.OrdinalIgnoreCase);
        // A reverse-going bundle can straddle the branch cut at +/- pi.
        // Unwrap around one ray before forming its intensity centroid.
        var x0 = centroid ? centered[0].X : 0;
        var y0 = centroid ? centered[0].Y : 0;
        var offsets = new SpotRayData[centered.Count];
        for (var i = 0; i < centered.Count; i++)
        {
            var ray = centered[i];
            offsets[i] = ray with
            {
                X = Math.IEEERemainder((ray.X - x0) / scale, Math.Tau),
                Y = Math.IEEERemainder((ray.Y - y0) / scale, Math.Tau)
            };
        }
        if (!centroid) return offsets;
        var point = SpotAnalysisEngine.Centroid(offsets);
        for (var i = 0; i < offsets.Length; i++)
            offsets[i] = offsets[i] with { X = offsets[i].X - point.X, Y = offsets[i].Y - point.Y };
        return offsets;
    }

    // Angular PSF axes sample [-N/2, N/2) for even N. Reversing optical Y
    // into bitmap row order places its zero one row above the X zero column.
    private static int PsfCenterColumn(int width, bool angularRaster) =>
        angularRaster ? width / 2 : (width - 1) / 2;

    private static double[,] DeltaPsf(int size, bool angularRaster)
    {
        var psf = new double[size, size];
        psf[(size - 1) / 2, PsfCenterColumn(size, angularRaster)] = 1;
        return psf;
    }

    private static (double X, double Y) SamplingFieldCenter(Optic optic, ImageSimulationConfig config)
    {
        var scale = optic.SequentialRayTracer.RayGenerator.ExtendedSourceFieldRadius is { } radius
            ? FieldCoordinates.MaximumRadius(optic.Fields) / radius : 1;
        return (config.FieldCenterX * scale, config.FieldCenterY * scale);
    }

    private static (double HalfX, double HalfY) ResolveNormalizedFieldExtent(
        Optic optic,
        double fieldHeight,
        int width,
        int height)
    {
        var maximumField = FieldCoordinates.MaximumRadius(optic.Fields);
        if (optic.SequentialRayTracer.RayGenerator.ExtendedSourceFieldRadius is { } samplingRadius)
        {
            var halfHeight = (fieldHeight > 0 ? fieldHeight / 2 : maximumField) / samplingRadius;
            return (halfHeight * width / height, halfHeight);
        }
        var halfY = fieldHeight > 0 && maximumField > 1e-12
            ? Math.Clamp(fieldHeight / (2 * maximumField), 1e-9, 1)
            : 1;
        var halfX = Math.Clamp(halfY * width / Math.Max(1.0, height), 1e-9, 1);
        return (halfX, halfY);
    }

    private static RayTraceSample? TraceGeometricImageSample(Optic optic, double hx, double hy, double wavelength)
    {
        var bundle = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(hx, hy, 0, 0, wavelength,
            aimAtStop: optic.RayAimingEnabled);
        var image = optic.SurfaceGroup.Items.Count - 1;
        if (image < 0) return null;
        using var trace = optic.SequentialRayTracer.Trace(bundle,
            TraceRequest.FinalOnly(false) with { ComputeOpticalPhase = false });
        if (trace.TryGetSample(0, image, out var sample) && !sample.Vignetted)
            return sample.ToRayTraceSample();
        // Distortion and detector pitch use the geometrical chief intercept even
        // for an annular pupil. Pupil flux and PSFs still use the physical apertures.
        return optic.SequentialRayTracer.DiagnoseAperturesForPower(bundle.Rays[0],
            stopAtIncidentImage: true).UnclippedImage;
    }

    private static Wavelength ResolveReferenceWavelength(Optic optic, ImageSimulationConfig config)
    {
        // RGB defines its own spectral system, with green as the central band for
        // the angular detector scale. A single-band image uses its selected chief.
        if (optic.ImageSpaceAfocal && (config.WavelengthsMicrometers.Count == 1
            || config.WavelengthsMicrometers.SequenceEqual(ImageSimulationConfig.RgbWavelengthsMicrometers)))
            return ResolveWavelength(optic, config.WavelengthsMicrometers[config.WavelengthsMicrometers.Count / 2]);
        var primary = optic.Wavelengths.FirstOrDefault(item => item.IsPrimary)
            ?? optic.Wavelengths.FirstOrDefault();
        var micrometers = primary?.Micrometers
            ?? config.WavelengthsMicrometers[config.WavelengthsMicrometers.Count / 2];
        return ResolveWavelength(optic, micrometers);
    }

    // Project onto a plane, then express the local scale in direction cosines
    // at the reference chief. At an oblique field the two detector axes are coupled.
    internal static Vector3D ProjectAfocalDirection(Vector3D direction, Vector3D chief)
    {
        var nz = Math.Abs(chief.Z);
        if (nz < 1e-12 || Math.Abs(direction.Z) < 1e-12 || direction.Z * chief.Z <= 0)
            throw new AnalysisDataUnavailableException("Image Simulation", "The field crosses the detector horizon.");
        var dx = direction.X / Math.Abs(direction.Z) - chief.X / nz;
        var dy = direction.Y / Math.Abs(direction.Z) - chief.Y / nz;
        // Jacobian of (u,v) / sqrt(1 + u² + v²) at the reference slope.
        var radial = chief.X * dx + chief.Y * dy;
        return new Vector3D(chief.X + nz * (dx - chief.X * radial),
            chief.Y + nz * (dy - chief.Y * radial), 0);
    }

    private static double EstimateDetectorPixelPitch(
        Optic optic,
        Wavelength wavelength,
        double halfFieldX,
        double halfFieldY,
        int width,
        int height,
        double fieldCenterX,
        double fieldCenterY)
    {
        if (optic.ImageSpaceAfocal)
        {
            var dx = halfFieldX / width;
            var dy = halfFieldY / height;
            var frame = optic.SurfaceGroup.Items[^1].CoordinateSystem;
            // Both diagonals span the same central source cell. For mapped
            // pitch vectors a,b their squared lengths sum to 2(|a|²+|b|²).
            // A single diagonal would fold the sign of local shear into pitch.
            double SquaredDiagonal(double offsetY)
            {
                var lo = TraceGeometricImageSample(optic, Math.Max(-1, fieldCenterX - dx),
                    Math.Clamp(fieldCenterY - offsetY, -1, 1), wavelength.Micrometers);
                var hi = TraceGeometricImageSample(optic, Math.Min(1, fieldCenterX + dx),
                    Math.Clamp(fieldCenterY + offsetY, -1, 1), wavelength.Micrometers);
                if (lo is null || hi is null) return double.NaN;
                var delta = frame.ToLocalDirection(hi.Direction - lo.Direction);
                return delta.X * delta.X + delta.Y * delta.Y;
            }
            var pitch = Math.Sqrt((SquaredDiagonal(dy) + SquaredDiagonal(-dy)) / 4);
            if (double.IsFinite(pitch) && pitch > 0) return pitch;
            throw new AnalysisDataUnavailableException("Image Simulation", "Could not resolve the central pixel in output direction cosines.");
        }
        try
        {
            var imageCoordinates = optic.SurfaceGroup.Items[^1].CoordinateSystem;
            (double X, double Y)? LocalHit(double hx, double hy)
            {
                var hit = TraceGeometricImageSample(optic, hx, hy, wavelength.Micrometers);
                if (hit is null) return null;
                var local = imageCoordinates.ToLocalPoint(hit.Position);
                return (local.X, local.Y);
            }
            var left = LocalHit(Math.Max(-1, fieldCenterX - halfFieldX), fieldCenterY);
            var right = LocalHit(Math.Min(1, fieldCenterX + halfFieldX), fieldCenterY);
            var bottom = LocalHit(fieldCenterX, Math.Max(-1, fieldCenterY - halfFieldY));
            var top = LocalHit(fieldCenterX, Math.Min(1, fieldCenterY + halfFieldY));
            var pitchX = left.HasValue && right.HasValue
                ? Math.Abs(right.Value.X - left.Value.X) / Math.Max(1, width - 1)
                : 0;
            var pitchY = bottom.HasValue && top.HasValue
                ? Math.Abs(top.Value.Y - bottom.Value.Y) / Math.Max(1, height - 1)
                : 0;
            var pitch = new[] { pitchX, pitchY }
                .Where(value => double.IsFinite(value) && value > 1e-12)
                .DefaultIfEmpty(0)
                .Average();
            if (pitch > 0)
            {
                return pitch;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or ArgumentException
            or ArithmeticException)
        {
        }

        var fNumber = Math.Max(1e-6, DiffractionEngine.WorkingFNumber(optic, (0, 0), wavelength, aimAtStop: optic.RayAimingEnabled));
        return Math.Max(1e-6, wavelength.Micrometers * 1e-3 * fNumber / 2);
    }

    internal static void ApplyRelativeIllumination(
        double[,] source,
        Optic optic,
        Wavelength wavelength,
        double halfFieldX,
        double halfFieldY,
        int rayDensity,
        double fieldCenterX,
        double fieldCenterY,
        bool usePolarization = false)
    {
        var grid = ImageIlluminationGrid(optic, wavelength, halfFieldX, halfFieldY, rayDensity,
            fieldCenterX, fieldCenterY, usePolarization, relativeIllumination: true);
        ApplyIlluminationGrid(source, grid, grid.Cast<double>().Max(), optic.ImageSpaceAfocal);
    }

    private static double[,] ImageIlluminationGrid(Optic optic, Wavelength wavelength,
        double halfFieldX, double halfFieldY, int rayDensity, double fieldCenterX, double fieldCenterY,
        bool usePolarization, bool relativeIllumination, int rows = 9, int columns = 9)
    {
        if (relativeIllumination && !optic.ImageSpaceAfocal) IlluminationMetrics.RequireRelativeIllumination(optic);
        var fieldIndices = new int[rows, columns];
        var fields = new Dictionary<(double X, double Y), int>();
        for (var row = 0; row < rows; row++)
        {
            var maximumY = Math.Min(1, fieldCenterY + halfFieldY);
            var minimumY = Math.Max(-1, fieldCenterY - halfFieldY);
            var hy = maximumY + ((minimumY - maximumY) * (rows == 1 ? .5 : (double)row / (rows - 1)));
            for (var column = 0; column < columns; column++)
            {
                var minimumX = Math.Max(-1, fieldCenterX - halfFieldX);
                var maximumX = Math.Min(1, fieldCenterX + halfFieldX);
                var hx = minimumX + ((maximumX - minimumX) * (columns == 1 ? .5 : (double)column / (columns - 1)));
                if (!fields.TryGetValue((hx, hy), out var index))
                {
                    index = fields.Count;
                    fields.Add((hx, hy), index);
                }
                fieldIndices[row, column] = index;
            }
        }

        var ordered = fields.OrderBy(pair => pair.Value).Select(pair => pair.Key).ToArray();
        var powers = optic.ImageSpaceAfocal
            ? ordered.Select(field => AngularImagePower(optic, field, wavelength, rayDensity, usePolarization, relativeIllumination)).ToArray()
            : relativeIllumination
            ? IlluminationMetrics.EvaluateFields(optic, ordered, wavelength.Micrometers, rayDensity,
                usePolarization: usePolarization).Select(sample => sample.ProjectedCosineArea).ToArray()
            : ordered.Select(field =>
            {
                var ray = optic.SequentialRayTracer.RayGenerator.GenerateGeneric(field.X, field.Y, 0, 0,
                    wavelength.Micrometers, optic.RayAimingEnabled).Rays.Single();
                var trace = optic.SequentialRayTracer.DiagnoseAperturesForPower(ray, stopAtIncidentImage: true, usePolarization: true);
                return trace.InsideAllApertures ? trace.PolarizationWeightedIntensity ?? 0 : 0;
            }).ToArray();
        var grid = new double[rows, columns];
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
                grid[row, column] = powers[fieldIndices[row, column]];
        return grid;
    }

    private static double AngularImagePower(Optic optic, (double X, double Y) field, Wavelength wavelength,
        int density, bool polarized, bool integratePupil)
    {
        var tracer = optic.SequentialRayTracer;
        var bundle = integratePupil
            ? tracer.RayGenerator.GenerateNormalizedPupilSamples(field.X, field.Y, wavelength.Micrometers,
                SpotAnalysisEngine.CreatePupilSamples(Math.Max(2, density), "uniform"), aimAtStop: optic.RayAimingEnabled)
            : tracer.RayGenerator.GenerateGeneric(field.X, field.Y, 0, 0, wavelength.Micrometers, optic.RayAimingEnabled);
        var power = 0.0;
        if (polarized)
        {
            foreach (var ray in bundle.Rays)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var trace = tracer.DiagnoseAperturesForPower(ray, stopAtIncidentImage: true, usePolarization: true);
                if (trace.InsideAllApertures) power += trace.PolarizationWeightedIntensity ?? 0;
            }
        }
        else
        {
            using var trace = tracer.Trace(bundle, TraceRequest.FinalOnly(false) with { ComputeOpticalPhase = false });
            var image = optic.SurfaceGroup.Items.Count - 1;
            for (var i = 0; i < bundle.Rays.Count; i++)
                if (trace.TryGetSample(i, image, out var hit) && !hit.Vignetted) power += hit.Intensity;
        }
        return power / bundle.Rays.Count;
    }

    internal static void ApplyIlluminationGrid(double[,] source, double[,] illumination, double maximum, bool fieldsAtEdges)
    {
        if (maximum <= 0) { Array.Clear(source); return; }
        for (var row = 0; row < source.GetLength(0); row++)
        {
            var y = SampledFieldPosition(row, source.GetLength(0), illumination.GetLength(0), fieldsAtEdges);
            for (var column = 0; column < source.GetLength(1); column++)
            {
                var x = SampledFieldPosition(column, source.GetLength(1), illumination.GetLength(1), fieldsAtEdges);
                source[row, column] *= Bilinear(illumination, y, x) / maximum;
            }
        }
    }

    public static double[,] SpatiallyVariableConvolution(
        double[,] source,
        IReadOnlyList<double[,]> eigenPsfs,
        double[,,] coefficientMaps,
        double[,] meanPsf)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(eigenPsfs);
        ArgumentNullException.ThrowIfNull(coefficientMaps);
        ArgumentNullException.ThrowIfNull(meanPsf);
        if (coefficientMaps.GetLength(0) != eigenPsfs.Count
            || coefficientMaps.GetLength(1) != source.GetLength(0)
            || coefficientMaps.GetLength(2) != source.GetLength(1))
            throw new ArgumentException("Coefficient maps must match the source and EigenPSF count.", nameof(coefficientMaps));
        var largestHeight = Math.Max(meanPsf.GetLength(0), eigenPsfs.Count == 0 ? 0 : eigenPsfs.Max(psf => psf.GetLength(0)));
        var largestWidth = Math.Max(meanPsf.GetLength(1), eigenPsfs.Count == 0 ? 0 : eigenPsfs.Max(psf => psf.GetLength(1)));
        AnalysisResourceLimits.ValidateConvolutionWork(source.GetLength(1), source.GetLength(0),
            largestWidth, largestHeight, 1 + eigenPsfs.Count);
        var output = ConvolveSame(source, meanPsf);
        for (var component = 0; component < eigenPsfs.Count; component++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var weighted = new double[source.GetLength(0), source.GetLength(1)];
            for (var row = 0; row < source.GetLength(0); row++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                for (var column = 0; column < source.GetLength(1); column++)
                {
                    weighted[row, column] = source[row, column] * coefficientMaps[component, row, column];
                }
            }

            var convolved = ConvolveSame(weighted, eigenPsfs[component]);
            for (var row = 0; row < source.GetLength(0); row++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                for (var column = 0; column < source.GetLength(1); column++)
                {
                    output[row, column] += convolved[row, column];
                }
            }
        }

        return output;
    }

    public static (double X, double Y)[,] GenerateDistortionGrid(
        Optic optic,
        Wavelength wavelength,
        int height,
        int width,
        int numGridPoints = 25,
        int degree = 5,
        double halfFieldX = 1,
        double halfFieldY = 1,
        Wavelength? referenceWavelength = null,
        double fieldCenterX = 0,
        double fieldCenterY = 0,
        int padding = 0, double detectorPitch = 0, int detectorWidth = 0, int detectorHeight = 0)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        AnalysisResourceLimits.ValidateSimulationDimensions(width, height, "Distortion source");
        detectorWidth = detectorWidth > 0 ? detectorWidth : width;
        detectorHeight = detectorHeight > 0 ? detectorHeight : height;
        numGridPoints = AnalysisResourceLimits.ValidateImageDistortion(detectorWidth, detectorHeight, numGridPoints, degree);
        if (padding < 0 || 2L * padding >= Math.Min(width, height))
            throw new ArgumentOutOfRangeException(nameof(padding), "The guard band must leave a nonempty active image.");
        var activeWidth = width - 2 * padding;
        var activeHeight = height - 2 * padding;
        using var progress = ComputationProgress.BeginPhase(ComputationStage.Distortion, detectorHeight);
        optic = RealImageFieldConversion.ForImageSimulation(optic);
        halfFieldX = Math.Clamp(Math.Abs(halfFieldX), 1e-9, 1);
        halfFieldY = Math.Clamp(Math.Abs(halfFieldY), 1e-9, 1);
        referenceWavelength ??= wavelength;
        var imageCoordinates = optic.SurfaceGroup.Items[^1].CoordinateSystem;
        var chiefDirection = Vector3D.Zero;
        var detectorCenter = Vector3D.Zero;
        if (!optic.ImageSpaceAfocal && detectorPitch > 0)
        {
            var chief = TraceGeometricImageSample(optic, fieldCenterX, fieldCenterY, referenceWavelength.Micrometers)
                ?? throw new AnalysisDataUnavailableException("Image Simulation", "Missing detector reference chief ray.");
            detectorCenter = imageCoordinates.ToLocalPoint(chief.Position);
        }
        if (optic.ImageSpaceAfocal)
        {
            var chief = TraceGeometricImageSample(optic, fieldCenterX, fieldCenterY, referenceWavelength.Micrometers)
                ?? throw new AnalysisDataUnavailableException("Image Simulation", "Missing detector reference chief ray.");
            chiefDirection = imageCoordinates.ToLocalDirection(chief.Direction);
            if (detectorPitch == 0) detectorPitch = EstimateDetectorPixelPitch(optic, referenceWavelength, halfFieldX, halfFieldY,
                activeWidth, activeHeight, fieldCenterX, fieldCenterY);
        }
        var count = checked(numGridPoints * numGridPoints);
        var realX = new double[count];
        var realY = new double[count];
        var referenceX = new double[count];
        var referenceY = new double[count];
        var fieldX = new double[count];
        var fieldY = new double[count];
        var minimumFieldX = Math.Max(-1, fieldCenterX - halfFieldX);
        var maximumFieldX = Math.Min(1, fieldCenterX + halfFieldX);
        var minimumFieldY = Math.Max(-1, fieldCenterY - halfFieldY);
        var maximumFieldY = Math.Min(1, fieldCenterY + halfFieldY);
        var index = 0;
        for (var row = 0; row < numGridPoints; row++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var normalizedY = -1.0 + (2.0 * row / (numGridPoints - 1));
            var hy = minimumFieldY + ((maximumFieldY - minimumFieldY) * row / (numGridPoints - 1));
            for (var column = 0; column < numGridPoints; column++)
            {
                var normalizedX = -1.0 + (2.0 * column / (numGridPoints - 1));
                var hx = minimumFieldX + ((maximumFieldX - minimumFieldX) * column / (numGridPoints - 1));
                var final = TraceGeometricImageSample(optic, hx, hy, wavelength.Micrometers)
                    ?? throw new InvalidOperationException("Distortion-grid ray did not reach the image surface.");
                var reference = optic.ImageSpaceAfocal || wavelength.Micrometers == referenceWavelength.Micrometers ? final
                    : TraceGeometricImageSample(optic, hx, hy, referenceWavelength.Micrometers)
                    ?? throw new InvalidOperationException("Reference distortion-grid ray did not reach the image surface.");
                // The detector grid and source field rotate with their frames, not global X/Y.
                var local = optic.ImageSpaceAfocal ? ProjectAfocalDirection(imageCoordinates.ToLocalDirection(final.Direction), chiefDirection) : imageCoordinates.ToLocalPoint(final.Position);
                var localReference = optic.ImageSpaceAfocal ? local : imageCoordinates.ToLocalPoint(reference.Position);
                realX[index] = local.X;
                realY[index] = local.Y;
                referenceX[index] = localReference.X;
                referenceY[index] = localReference.Y;
                fieldX[index] = normalizedX;
                fieldY[index] = normalizedY;
                index++;
            }
        }

        // Fit in a centered unit box: absolute world coordinates make high-order
        // monomials nearly parallel even after max-absolute-value scaling.
        var centerX = realX.Min() + (realX.Max() - realX.Min()) / 2;
        var centerY = realY.Min() + (realY.Max() - realY.Min()) / 2;
        var scaleX = (realX.Max() - realX.Min()) / 2;
        var scaleY = (realY.Max() - realY.Min()) / 2;
        if (!double.IsFinite(centerX) || !double.IsFinite(centerY)
            || !double.IsFinite(scaleX) || !double.IsFinite(scaleY) || scaleX <= 0 || scaleY <= 0)
            throw new AnalysisDataUnavailableException("Image Simulation Distortion",
                "a finite, nondegenerate two-dimensional chief-ray mapping is required");
        var featureCount = checked((degree + 1) * (degree + 2) / 2);
        var design = new double[count, featureCount];
        for (index = 0; index < count; index++)
        {
            FillPolynomialFeatures(design, index, (realX[index] - centerX) / scaleX, (realY[index] - centerY) / scaleY, degree);
        }

        double[] coefficientX;
        double[] coefficientY;
        try
        {
            coefficientX = QrLeastSquares.Solve(design, fieldX, requireFullRank: true);
            coefficientY = QrLeastSquares.Solve(design, fieldY, requireFullRank: true);
        }
        catch (InvalidOperationException exception)
        {
            throw new AnalysisDataUnavailableException("Image Simulation Distortion",
                $"the inverse distortion fit is not uniquely resolved: {exception.Message}");
        }
        var minX = referenceX.Min();
        var maxX = referenceX.Max();
        var minY = referenceY.Min();
        var maxY = referenceY.Max();
        if (!double.IsFinite(detectorPitch) || detectorPitch < 0)
            throw new ArgumentOutOfRangeException(nameof(detectorPitch));
        var grid = new (double X, double Y)[detectorHeight, detectorWidth];
        var features = new double[featureCount];
        // The detector is a tensor-product lattice. Each column has the same
        // normalized X in every row: reuse the exact Math.Pow values rather
        // than recomputing both powers for every polynomial term and pixel.
        var xPowers = new double[detectorWidth, degree + 1];
        for (var column = 0; column < detectorWidth; column++)
        {
            var x = optic.ImageSpaceAfocal ? chiefDirection.X + (column - (detectorWidth - 1) * .5) * detectorPitch
                : detectorPitch > 0 ? detectorCenter.X + (column - (detectorWidth - 1) * .5) * detectorPitch
                : activeWidth == 1 ? (minX + maxX) / 2 + (maxX - minX) * (column - padding)
                : minX + ((maxX - minX) * (column - padding) / (activeWidth - 1.0));
            for (var power = 0; power <= degree; power++) xPowers[column, power] = Math.Pow((x - centerX) / scaleX, power);
        }
        var yPowers = new double[degree + 1];
        for (var row = 0; row < detectorHeight; row++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            // Fit only traced active fields. The guard extends the same detector lattice;
            // it contains PSF spillover, without adding object fields or rescaling them.
            var y = optic.ImageSpaceAfocal ? chiefDirection.Y + ((detectorHeight - 1) * .5 - row) * detectorPitch
                : detectorPitch > 0 ? detectorCenter.Y + ((detectorHeight - 1) * .5 - row) * detectorPitch
                : activeHeight == 1
                ? (minY + maxY) / 2 + (minY - maxY) * (row - padding)
                : maxY + ((minY - maxY) * (row - padding) / (activeHeight - 1.0));
            for (var power = 0; power <= degree; power++) yPowers[power] = Math.Pow((y - centerY) / scaleY, power);
            for (var column = 0; column < detectorWidth; column++)
            {
                var feature = 0;
                for (var order = 0; order <= degree; order++)
                    for (var power = 0; power <= order; power++)
                        features[feature++] = xPowers[column, power] * yPowers[order - power];
                var sourceX = Dot(features, coefficientX);
                var sourceY = -Dot(features, coefficientY);
                // FieldHeight spans the outer pixel edges. WarpImage indexes pixel centers.
                if (optic.ImageSpaceAfocal)
                {
                    grid[row, column] = (sourceX * activeWidth / Math.Max(1.0, width - 1),
                        sourceY * activeHeight / Math.Max(1.0, height - 1));
                    continue;
                }
                grid[row, column] = padding == 0 ? (sourceX, sourceY)
                    : (sourceX * Math.Max(1, activeWidth - 1) / (width - 1.0),
                        sourceY * Math.Max(1, activeHeight - 1) / (height - 1.0));
            }
            progress.CompleteOne();
        }

        return grid;
    }

    public static double[,] WarpImage(double[,] source, (double X, double Y)[,] grid)
        => WarpImage(source, grid, angular: false);

    internal static double[,] WarpImage(double[,] source, (double X, double Y)[,] grid, bool angular,
        int binWindow = 0, bool hasHalo = false, double[,]? concentration = null, int padding = 0)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(grid);
        int halo = hasHalo ? 1 : 0;
        int sourceWidth = source.GetLength(1) - 2 * halo, sourceHeight = source.GetLength(0) - 2 * halo;
        AnalysisResourceLimits.ValidateSimulationDimensions(sourceWidth, sourceHeight, "Warp source");
        var height = grid.GetLength(0);
        var width = grid.GetLength(1);
        AnalysisResourceLimits.ValidateSimulationOutputDimensions(width, height, "Warp output");
        var output = new double[height, width];
        bool binned = angular && binWindow > 0 && width == sourceWidth && height == sourceHeight
            && width > 1 && height > 1;
        if (hasHalo && !binned) throw new ArgumentException("A convolution halo requires matching angular bins.");
        var registration = binned ? AngularBinRegistration.Measure(grid) : default;
        for (var row = 0; row < height; row++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var column = 0; column < width; column++)
            {
                // Distortion grids sample the endpoint pixel centers, not the outer pixel edges.
                var point = grid[row, column];
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)
                    || source.GetLength(1) == 1 && Math.Abs(point.X) > 1
                    || source.GetLength(0) == 1 && Math.Abs(point.Y) > 1)
                    continue;
                var sourceX = (point.X + 1) * (sourceWidth - 1) / 2;
                var sourceY = (point.Y + 1) * (sourceHeight - 1) / 2;
                if (sourceX <= -1 || sourceX >= sourceWidth
                    || sourceY <= -1 || sourceY >= sourceHeight)
                    continue;
                if (binned)
                {
                    double pointWeight = 0;
                    if (concentration is not null)
                    {
                        var fy = SampledFieldPosition(sourceY - padding, height - 2 * padding, concentration.GetLength(0), true);
                        var fx = SampledFieldPosition(sourceX - padding, width - 2 * padding, concentration.GetLength(1), true);
                        pointWeight = Math.Sqrt(Bilinear(concentration, fy, fx));
                    }
                    output[row, column] = registration.Sample(source, grid, row, column, sourceX, sourceY,
                        binWindow, halo, pointWeight);
                    continue;
                }
                output[row, column] = angular
                    ? SampleAngularIrradiance(source, sourceX, sourceY)
                    : BilinearWithZeroPadding(source, sourceY, sourceX);
            }
        }

        return output;
    }

    // Keep the optical inverse map in physical pixel centres. The discrete
    // geometric image uses one-based bins from the lower left. Registration
    // spans the first edge to the last centre (N - 1/2 pitches). It belongs
    // to the final raster, never to a chief ray or to the distortion fit.
    private readonly record struct AngularBinRegistration(bool SpansField, bool MirrorRows, bool ExpandsBothAxes)
    {
        public static AngularBinRegistration Measure((double X, double Y)[,] grid)
        {
            int h = grid.GetLength(0), w = grid.GetLength(1);
            bool left = false, right = false, above = false, below = false, symmetric = true;
            const double roundoff = 128 * 2.2204460492503131e-16;
            for (int r = 0; r < h; r++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                for (int c = 0; c < w; c++)
                {
                    var p = grid[r, c];
                    var opposite = grid[h - 1 - r, c];
                    left |= p.X < -1 - roundoff;
                    right |= p.X > 1 + roundoff;
                    above |= p.Y < -1 - roundoff;
                    below |= p.Y > 1 + roundoff;
                    symmetric &= Math.Abs(p.X - opposite.X) <= roundoff && Math.Abs(p.Y + opposite.Y) <= roundoff;
                }
            }
            // A translated lattice can extend past one side without
            // expanding. Require both extents before using the plane response.
            return new(left || right || above || below, symmetric, left && right && above && below);
        }

        public double Sample(double[,] source, (double X, double Y)[,] grid,
            int r, int c, double x, double y, int window, int halo, double pointWeight)
        {
            int h = grid.GetLength(0), w = grid.GetLength(1);
            double dx = Math.Min(x, w - 1 - x), dy = Math.Min(y, h - 1 - y);
            bool outside = dx < -.5 || dy < -.5;
            if (outside && (halo == 0 || pointWeight <= 0 || pointWeight >= 1)) return 0;
            double coverage = 1;
            var physicalX = x;
            var physicalY = y;
            // For a unit-mass PSF, 1 / sum(p²) is its effective number of
            // bins. In the limiting one-bin case retain the point intercept.
            var concentration = pointWeight * pointWeight;
            var effectiveBins = concentration > 0 ? 1 / concentration : 1;
            var multipleBins = Math.Clamp(effectiveBins - 1, 0, 1);
            double binWeight = 0, binValue = 0, rimWeight = 0, rimValue = 0;
            double projectedCell = 0, projectedShare = 0;
            // At a clipped field edge the point reconstruction only has
            // two-sided support on the largest centred square that fits.
            // Weight it by that area relative to the PSF and its halo, then
            // renormalize. A single-bin kernel stays a point response.
            if (pointWeight is > 0 and < 1)
            {
                var side = Math.Clamp(2 * Math.Min(dx, dy) / (window + 2d * halo), 0, 1);
                var supported = pointWeight * side * side;
                pointWeight = supported / (1 - pointWeight + supported);
            }
            if (SpansField || multipleBins > 0)
            {
                int left = Math.Max(c - 1, 0), right = Math.Min(c + 1, w - 1);
                int top = Math.Max(r - 1, 0), bottom = Math.Min(r + 1, h - 1);
                double u = SpansField ? (c + 1d) / (2 * w - 1) : 0;
                double v = SpansField ? (MirrorRows && r < h / 2 ? r + 1d : r - h) / (2 * h - 1) : 0;
                // Apply the local inverse Jacobian, including cross-axis distortion.
                double xx = .5 * (w - 1) * (grid[r, right].X - grid[r, left].X) / (right - left);
                double xy = .5 * (w - 1) * (grid[bottom, c].X - grid[top, c].X) / (bottom - top);
                double yx = .5 * (h - 1) * (grid[r, right].Y - grid[r, left].Y) / (right - left);
                double yy = .5 * (h - 1) * (grid[bottom, c].Y - grid[top, c].Y) / (bottom - top);
                double sx = u * xx + v * xy;
                double sy = u * yx + v * yy;
                if (!double.IsFinite(sx) || !double.IsFinite(sy))
                    return SampleAngularIrradiance(source, halo + x, halo + y);
                // The geometric convolution already integrates a unit cell.
                // Project the remaining displacement (J - I) of that square
                // onto each axis. A wider footprint cannot be handled by a
                // two-cell overlap, so keep the continuous reconstruction.
                var widthX = Math.Abs(xx - 1) + Math.Abs(xy);
                var widthY = Math.Abs(yy - 1) + Math.Abs(yx);
                bool projectable = halo > 0 && multipleBins > 0 && widthX < 1 && widthY < 1;
                if (SpansField)
                {
                    var edgeWeight = multipleBins * concentration;
                    var integrated = projectable ? multipleBins : 0;
                    coverage *= RegisteredCoverage(x + sx, w, dx, c == w - 1, edgeWeight, integrated, xx - 1, xy);
                    coverage *= RegisteredCoverage(y + sy, h, dy, r == 0 || MirrorRows && r == h - 1,
                        edgeWeight, integrated, yy - 1, yx);
                }
                // With a real convolution halo, an in-bounds integrated cell
                // does not need a second reconstruction at the detector rim.
                // Project the footprint before testing its outer half pitch.
                if (projectable && dx >= -.5 * (1 + widthX) && dy >= -.5 * (1 + widthY))
                {
                    if (!SpansField && multipleBins == 1)
                        return Project(source, halo, x, y, xx, xy, yx, yy);
                    // At the folded outer strip the plane controls recover
                    // both unregistered coordinates. Keep the actual local
                    // convolution, including shear and partial cell areas.
                    if (MirrorRows && ExpandsBothAxes && multipleBins == 1 && dx >= 0 && dy >= 0
                        && xx >= 1 && yy >= 1 && OuterFold(w - 1 - c, x - c, Math.Max(widthX, widthY)))
                        return Project(source, halo, x, y, xx, xy, yx, yy);
                    // The last half cell has no symmetric neighbours. Beyond
                    // it, restore the interior reconstruction over half the
                    // equivalent PSF side (effectiveBins is an area).
                    var rimWidth = .5 * Math.Min(window, Math.Sqrt(effectiveBins));
                    var clearance = Math.Max(0, Math.Min(dx, dy) - .5);
                    if (SpansField && clearance < rimWidth && c > 0 && c < w - 1 && r > 0 && r < h - 1)
                    {
                        rimWeight = multipleBins * (1 - clearance / rimWidth);
                        rimValue = Project(source, halo, x, y, xx, xy, yx, yy);
                        double crossX = CrossingWeight(grid, r, c, window / 2, x + sx, true, xx, xy);
                        double crossY = CrossingWeight(grid, r, c, window / 2, y + sy, false, yy, yx);
                        // A crossing on one axis does not move the other
                        // coordinate. At a corner integrate the product weights.
                        if (crossX > 0)
                            rimValue += crossX * (Project(source, halo, x + sx, y, xx, xy, yx, yy) - rimValue);
                        if (crossY > 0)
                        {
                            var shifted = Project(source, halo, x, y + sy, xx, xy, yx, yy);
                            if (crossX > 0)
                                shifted += crossX * (Project(source, halo, x + sx, y + sy, xx, xy, yx, yy) - shifted);
                            rimValue += crossY * (shifted - rimValue);
                        }
                        if (rimWeight == 1) return rimValue;
                    }
                }
                if (projectable && SpansField && (c == 0 || c == w - 1) != (r == 0 || r == h - 1))
                {
                    // On a single terminal edge the registration may move
                    // the intercept back into the active cell. Only the
                    // portion backed by active bins can replace the existing
                    // halo reconstruction. Corners have two truncated axes.
                    bool horizontal = c == 0 || c == w - 1;
                    double offset = horizontal ? x : y;
                    double shift = horizontal ? sx : sy;
                    if ((horizontal ? dx : dy) < 0 && (offset < 0 ? shift > 0 : shift < 0))
                    {
                        double px = RegisteredOverlap(x + sx, xx - 1, xy);
                        double py = RegisteredOverlap(y + sy, yy - 1, yx);
                        rimWeight = multipleBins * Coverage(px, w) * Coverage(py, h);
                        rimValue = BilinearWithZeroPadding(source, halo + py, halo + px);
                        if (rimWeight == 1) return rimValue;
                    }
                }
                if (outside) return rimWeight * rimValue;
                // Only the normal component reverses across a folded field.
                // The overlap at the fold is measured in output pitches,
                // independently of the size of the convolution kernel.
                var fold = MirrorRows && ExpandsBothAxes
                    ? FoldOverlap(Math.Abs(r - .5 * (h - 1)), yy - 1) : 0;
                var normal = MirrorRows ? Math.Min(1, Math.Abs(2 * y - (h - 1)) / window) : 1;
                if (multipleBins > 0 && widthX <= 1 && widthY <= 1)
                {
                    // A detector window can project onto a smaller part of the
                    // source. Its width on each axis is the L1 norm of the
                    // corresponding Jacobian row times the window width.
                    var radius = .5 * Math.Min(window, effectiveBins);
                    var radiusX = Math.Min(radius, .5 * window * (Math.Abs(xx) + Math.Abs(xy)));
                    var radiusY = Math.Min(radius, .5 * window * (Math.Abs(yx) + Math.Abs(yy)));
                    // The excess effective bin count is an area. Use its
                    // linear extent for the transition from a point response.
                    var spread = Math.Sqrt(multipleBins);
                    var shiftY = sy * normal;
                    if (SpansField && spread < 1 && Math.Max(widthX, widthY) > 0)
                    {
                        // An already integrated PSF wider than the residual
                        // displacement covers that displacement. Taper this
                        // correction where the projected square spans a tie.
                        var confidence = Math.Min(CellMargin(x + sx, widthX), CellMargin(y + shiftY, widthY));
                        spread += confidence * (Math.Min(1, spread / Math.Max(widthX, widthY)) - spread);
                    }
                    binWeight = spread * Math.Clamp(Math.Min(dx - radiusX, dy - radiusY), 0, 1);
                    if (binWeight > 0)
                    {
                        // Only the vertical registration changes sign at
                        // the mirror axis. Keep the horizontal overlap there.
                        binValue = BilinearWithZeroPadding(source,
                            halo + (SpansField ? RegisteredOverlap(y + shiftY, yy - 1, yx) : OverlapCoordinate(y, widthY)),
                            halo + (SpansField ? RegisteredOverlap(x + sx, xx - 1, xy) : OverlapCoordinate(x, widthX)));
                        if (fold > 0)
                            binValue += fold * (Project(source, halo, x, y + shiftY, xx, xy, yx, yy) - binValue);
                        if (binWeight == 1) return coverage * binValue;
                    }
                }
                // A complete convolution window is needed for the interior
                // convention. Return continuously to the actual intercept at
                // the support boundary and across the reflected half field.
                // The integrated weight of the linear tent over a fraction
                // t of its half-width is 1 - (1-t)^2. The reflection axis
                // is not an object edge; continue its signed offset linearly.
                var t = Math.Clamp(2 * Math.Min(dx, dy) / window, 0, 1);
                var blend = t * (2 - t);
                if (halo > 0 && SpansField && multipleBins > 0 && widthX < 1 && widthY < 1 && dx >= 0 && dy >= 0)
                {
                    // The residual square stays integrated even for a partially
                    // supported window. Taper its centre, not its width.
                    var px = x + blend * sx;
                    var py = y + blend * normal * sy;
                    projectedCell = Project(source, halo, px, py, xx, xy, yx, yy);
                    if (fold > 0)
                        projectedCell += fold * (Project(source, halo, x, py, xx, xy, yx, yy) - projectedCell);
                    projectedShare = multipleBins;
                }
                x += blend * normal * sx;
                y += blend * normal * sy;
            }
            if (outside) return 0;
            // A footprint straddling the active border still receives PSF
            // spill from illuminated neighbours. Integrate the two fractions
            // using the actually convolved samples on both sides.
            if (halo > 0 && (dx < 0 || dy < 0))
                return rimWeight * rimValue + (1 - rimWeight) * coverage * BilinearWithZeroPadding(source,
                    halo + (dy < 0 ? y : BinCoordinate(y)), halo + (dx < 0 ? x : BinCoordinate(x)));
            // A compact PSF can collapse to a single bin. In that limit retain
            // the continuous intercept instead of quantizing the object twice.
            // Broader kernels increasingly represent integrated cell power.
            var point = SampleAngularIrradiance(source, halo + physicalX, halo + physicalY);
            var cell = projectedShare == 1 ? projectedCell
                : projectedShare * projectedCell + (1 - projectedShare) *
                    SampleAngularIrradiance(source, halo + BinCoordinate(x), halo + BinCoordinate(y));
            var reconstructed = pointWeight * point + (1 - pointWeight) * cell;
            return rimWeight * rimValue + (1 - rimWeight) * coverage * (binWeight * binValue + (1 - binWeight) * reconstructed);
        }

        private static double Project(double[,] source, int halo, double x, double y,
            double xx, double xy, double yx, double yy) =>
            BilinearWithZeroPadding(source, halo + RegisteredOverlap(y, yy - 1, yx),
                halo + RegisteredOverlap(x, xx - 1, xy));

        private static double CellMargin(double x, double width) =>
            width == 0 ? 1 : Math.Min(1, 2 * Math.Abs(x - Math.Floor(x) - .5) / width);

        // Empirical detector registration from independent uniform plane
        // sweeps (validation/rechecks/2026-12-13/seq/registration). These are
        // raster phases in pixel pitches, never distances along optical rays.
        // The central reflected strip spans pitches [3,7] on each half.
        private static double FoldOverlap(double distance, double stretch)
        {
            // The available one-based shift at the midpoint is a quarter
            // pitch. The strip no longer overlaps if its outer half cell
            // drifts farther than this across the reflected extension.
            const double near = 3 - .5, far = 7 + .5;
            if (stretch < 0 || far * stretch > .25) return 0;
            return Math.Clamp(Math.Min(distance - near, far - distance), 0, 1);
        }

        // Independent plane sweeps (2026-12-13/edge-next/margin-check.csv).
        // In the [5,6) outward displacement interval a second four-pitch
        // strip occurs at the increasing, one-based X end. Only use its
        // measured domain: at most a quarter-pitch drift to the midpoint.
        private static bool OuterFold(int distance, double displacement, double drift) =>
            distance is >= 13 and <= 16 && displacement is >= 5 and < 6
            && .5 * (13 + 16) * drift <= .25;

        // Integrate over the measured distortion lattice. A secant across
        // the entire half-window misses curvature and pairs of crossings.
        private double CrossingWeight((double X, double Y)[,] grid, int row, int col, int radius,
            double registered, bool horizontal, double axial, double shear)
        {
            int h = grid.GetLength(0), w = grid.GetLength(1), count = horizontal ? w : h;
            double excess = Math.Max(-.5 - registered, registered - (count - .5));
            if (excess <= 0 || radius < 1) return 0;
            int sign = registered < 0 ? -1 : 1;
            double Axis(int y, int x) => horizontal ? grid[y, x].X : grid[y, x].Y;
            bool mirror = MirrorRows;
            double RegisteredAt(int i, out double normal, out double tangent)
            {
                int r = horizontal ? row : row - sign * i;
                int c = horizontal ? col - sign * i : col;
                double u = (c + 1d) / (2 * w - 1);
                double v = (mirror && r < h / 2 ? r + 1d : r - h) / (2 * h - 1);
                double du = .5 * (Axis(r, c + 1) - Axis(r, c - 1));
                double dv = .5 * (Axis(r + 1, c) - Axis(r - 1, c));
                double scale = .5 * (count - 1);
                normal = scale * (horizontal ? du : dv);
                tangent = scale * (horizontal ? dv : du);
                return scale * (1 + Axis(r, c) + (u * du + v * dv));
            }
            // A two-axis enlargement has a first outward bin transition
            // followed by recovery. Plane sweeps locate the transition
            // 3.5 pitches inward, with a phase interval of about 1/24 pitch.
            // Integrate over the full residual footprint, including shear.
            // For a one-dimensional field keep the window integral below.
            if (ExpandsBothAxes && axial > 1 && (horizontal ? sign > 0 : sign < 0 || MirrorRows))
            {
                var offset = sign * (registered - (horizontal ? col : row));
                var slope = axial * (1 + 1d / (2 * count - 1)) - 1;
                var phase = offset - 1.5 - 3.5 * slope;
                // A curved inverse map cannot be extrapolated reliably from
                // the rim. Interpolate displacement and both Jacobian terms
                // at the same half pitch. Short windows keep the local slope.
                int fourth = (horizontal ? col : row) - 4 * sign;
                if (radius >= 4 && fourth > 0 && fourth < count - 1)
                {
                    double a = RegisteredAt(3, out double na, out double ta);
                    double b = RegisteredAt(4, out double nb, out double tb);
                    double normal = .5 * (na + nb), tangent = .5 * (ta + tb);
                    if (double.IsFinite(a) && double.IsFinite(b) && normal > 1
                        && normal - 1 + Math.Abs(tangent) < 1)
                    {
                        phase = sign * (.5 * (a + b) - (horizontal ? col : row)) + 3.5 - 1.5;
                        axial = normal;
                        shear = tangent;
                    }
                }
                double Cumulative(double p) =>
                    RegisteredOverlap(Math.Clamp(.5 + p, 0, 1), axial - 1, shear);
                return Cumulative(phase) - Cumulative(phase - 1d / 24);
            }
            int far = (horizontal ? col : row) - sign * radius;
            if (far <= 0 || far >= count - 1) return 0;
            var previous = excess;
            double p = 0;
            for (int i = 1; i <= radius; i++)
            {
                double inward = RegisteredAt(i, out _, out _);
                if (!double.IsFinite(inward)) return 0;
                var current = excess - (sign * (registered - inward) - i);
                if ((previous > 0) != (current > 0))
                {
                    double t = (i - 1 + previous / (previous - current)) / radius;
                    double integral = t + Math.Sin(Math.PI * t) / Math.PI;
                    p += previous > 0 ? integral : -integral;
                }
                previous = current;
            }
            p = Math.Clamp(previous > 0 ? p + 1 : p, 0, 1);
            return 2 * p * (1 - p);
        }

        private static double Coverage(double t, int count) => Math.Clamp(Math.Min(t + 1, count - t), 0, 1);

        private static double RegisteredCoverage(double coordinate, int count, double distance,
            bool terminal, double weight, double integrated, double axial, double shear)
        {
            var covered = Coverage(coordinate, count);
            if (terminal)
            {
                // The detector clips the registered footprint. Using a full
                // pitch here would integrate an already binned PSF twice.
                // Only the continuous part retains the unit-width response.
                if (integrated == 0 || covered is 0 or 1) return covered;
                var area = Coverage(RegisteredOverlap(coordinate, axial, shear), count);
                return covered + integrated * (area - covered);
            }
            // Distortion can place an interior detector bin across the final
            // source centre. Only the straddling half-cell shares this loss.
            var overlap = Math.Max(0, 1 - 2 * Math.Abs(distance));
            return 1 - weight * overlap * (1 - covered);
        }

        // Projecting both components of the residual displacement of a
        // registered square gives the sum of two uniform variables. Its
        // marginal density has a plateau and two triangular shoulders.
        private static double RegisteredOverlap(double center, double axial, double shear)
        {
            var large = Math.Max(Math.Abs(axial), Math.Abs(shear));
            var small = Math.Min(Math.Abs(axial), Math.Abs(shear));
            if (small == 0) return OverlapCoordinate(center, large);
            var index = Math.Floor(center);
            var offset = center - index - .5;
            var distance = Math.Abs(offset);
            var remaining = .5 * (large + small) - distance;
            if (remaining <= 0) return offset < 0 ? index : index + 1;
            var tail = remaining >= small ? .5 - distance / large : .5 * (remaining / small) * (remaining / large);
            return index + (offset < 0 ? tail : 1 - tail);
        }

        private static double OverlapCoordinate(double center, double width)
        {
            var i = Math.Floor(center);
            var offset = center - i - .5;
            if (width == 0) return offset == 0 ? center : offset < 0 ? i : i + 1;
            return i + Math.Clamp(.5 + offset / width, 0, 1);
        }

        // Fourth-power inverse-distance weights for adjacent integrated
        // cells. Preserve the cell centres and the shared half-power boundary.
        private static double BinCoordinate(double t)
        {
            double i = Math.Floor(t), f = t - i;
            double a = f * f, b = (1 - f) * (1 - f);
            return i + a * a / (a * a + b * b);
        }
    }

    // Reconstruct convolved irradiance at the continuous inverse chief-ray intercept.
    // The outer half cells belong to the end samples. Outside the physical raster
    // there is no light. A guard band, when requested, is part of this raster.
    internal static double SampleAngularIrradiance(double[,] source, double x, double y)
    {
        int width = source.GetLength(1), height = source.GetLength(0);
        if (!(x >= -.5 && x < width - .5 && y >= -.5 && y < height - .5)) return 0;
        x = Math.Clamp(x, 0, width - 1);
        y = Math.Clamp(y, 0, height - 1);
        int ix = (int)x, iy = (int)y;
        double dx = x - ix, dy = y - iy;
        if (dx == 0 && dy == 0) return source[iy, ix];
        double Row(int row)
        {
            if (dx == 0) return source[row, ix];
            return InterpolateMonotone(source[row, Math.Max(ix - 1, 0)], source[row, ix],
                source[row, ix + 1], source[row, Math.Min(ix + 2, width - 1)], dx);
        }
        if (dy == 0) return Row(iy);
        return InterpolateMonotone(Row(Math.Max(iy - 1, 0)), Row(iy),
            Row(iy + 1), Row(Math.Min(iy + 2, height - 1)), dy);
    }

    // Uniform-grid Hermite interpolation. Harmonic slopes vanish at extrema,
    // so a bright point cannot introduce negative rings in a neighbouring cell.
    private static double InterpolateMonotone(double a, double b, double c, double d, double t)
    {
        static double Slope(double p, double q)
        {
            if (p == 0 || q == 0 || (p < 0) != (q < 0)) return 0;
            if (Math.Abs(p) > Math.Abs(q)) (p, q) = (q, p);
            return p / (.5 + .5 * (p / q));
        }
        var delta = c - b;
        if (delta == 0) return b;
        var left = Slope(b - a, delta);
        var right = Slope(delta, d - c);
        var value = b + t * t * (3 - 2 * t) * delta
            + t * (1 - t) * ((1 - t) * left - t * right);
        return Math.Clamp(value, Math.Min(b, c), Math.Max(b, c));
    }

    private static Wavelength ResolveWavelength(Optic optic, double micrometers)
    {
        return new Wavelength
        {
            Label = $"{micrometers:0.0000} um",
            Nanometers = micrometers * 1000,
            Weight = 1
        };
    }

    public static double[,,] ResizeCoefficientMaps(double[,,] source, int height, int width, int padding = 0)
    {
        if (padding < 0 || 2L * padding >= Math.Min(width, height))
            throw new ArgumentOutOfRangeException(nameof(padding), "The guard band must leave a nonempty active image.");
        var activeHeight = height - 2 * padding;
        var activeWidth = width - 2 * padding;
        var output = new double[source.GetLength(0), height, width];
        for (var component = 0; component < source.GetLength(0); component++)
        {
            for (var row = 0; row < activeHeight; row++)
            {
                var y = activeHeight == 1 ? 0 : row * (source.GetLength(1) - 1.0) / (activeHeight - 1.0);
                for (var column = 0; column < activeWidth; column++)
                {
                    var x = activeWidth == 1 ? 0 : column * (source.GetLength(2) - 1.0) / (activeWidth - 1.0);
                    output[component, row + padding, column + padding] = Bilinear(source, component, y, x);
                }
            }
        }

        return output;
    }

    private static double[,] ConvolveSame(double[,] source, double[,] kernel)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        var output = new double[source.GetLength(0), source.GetLength(1)];
        var startY = (kernel.GetLength(0) - 1) / 2;
        var startX = (kernel.GetLength(1) - 1) / 2;
        for (var row = 0; row < output.GetLength(0); row++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var column = 0; column < output.GetLength(1); column++)
            {
                if ((column & 31) == 0) ComputationCancellation.ThrowIfCancellationRequested();
                var sum = 0.0;
                for (var kernelY = 0; kernelY < kernel.GetLength(0); kernelY++)
                {
                    var sourceY = row + startY - kernelY;
                    if (sourceY < 0 || sourceY >= source.GetLength(0))
                    {
                        continue;
                    }

                    for (var kernelX = 0; kernelX < kernel.GetLength(1); kernelX++)
                    {
                        var sourceX = column + startX - kernelX;
                        if (sourceX >= 0 && sourceX < source.GetLength(1))
                        {
                            sum += source[sourceY, sourceX] * kernel[kernelY, kernelX];
                        }
                    }
                }

                output[row, column] = sum;
            }
        }

        return output;
    }

    public static double[,,] ZeroPad(double[,,] source, int padding)
    {
        padding = Math.Max(0, padding);
        var output = new double[
            source.GetLength(0),
            source.GetLength(1) + (2 * padding),
            source.GetLength(2) + (2 * padding)];
        for (var channel = 0; channel < source.GetLength(0); channel++)
        {
            for (var row = 0; row < source.GetLength(1); row++)
            {
                for (var column = 0; column < source.GetLength(2); column++)
                {
                    output[channel, row + padding, column + padding] = source[channel, row, column];
                }
            }
        }

        return output;
    }

    public static double[,,] NearestNeighborOversample(double[,,] source, int factor)
    {
        factor = Math.Clamp(factor, 1, 16);
        if (factor == 1)
        {
            return (double[,,])source.Clone();
        }

        var output = new double[
            source.GetLength(0),
            source.GetLength(1) * factor,
            source.GetLength(2) * factor];
        for (var channel = 0; channel < output.GetLength(0); channel++)
        {
            for (var row = 0; row < output.GetLength(1); row++)
            {
                for (var column = 0; column < output.GetLength(2); column++)
                {
                    output[channel, row, column] = source[channel, row / factor, column / factor];
                }
            }
        }

        return output;
    }

    internal static double[,,] TransformImage(double[,,] source, string flip, int rotationDegrees)
    {
        var horizontal = flip.Contains("Horizontal", StringComparison.OrdinalIgnoreCase)
            || flip.Contains("水平", StringComparison.Ordinal);
        var vertical = flip.Contains("Vertical", StringComparison.OrdinalIgnoreCase)
            || flip.Contains("垂直", StringComparison.Ordinal);
        var rotation = AnalysisResourceLimits.NormalizeImageRotation(rotationDegrees);
        var sourceHeight = source.GetLength(1);
        var sourceWidth = source.GetLength(2);
        var outputHeight = rotation is 90 or 270 ? sourceWidth : sourceHeight;
        var outputWidth = rotation is 90 or 270 ? sourceHeight : sourceWidth;
        var output = new double[source.GetLength(0), outputHeight, outputWidth];
        for (var channel = 0; channel < source.GetLength(0); channel++)
        {
            for (var row = 0; row < sourceHeight; row++)
            {
                for (var column = 0; column < sourceWidth; column++)
                {
                    var sourceRow = vertical ? sourceHeight - 1 - row : row;
                    var sourceColumn = horizontal ? sourceWidth - 1 - column : column;
                    var (targetRow, targetColumn) = rotation switch
                    {
                        90 => (sourceColumn, sourceHeight - 1 - sourceRow),
                        180 => (sourceHeight - 1 - sourceRow, sourceWidth - 1 - sourceColumn),
                        270 => (sourceWidth - 1 - sourceColumn, sourceRow),
                        _ => (sourceRow, sourceColumn)
                    };
                    output[channel, targetRow, targetColumn] = source[channel, row, column];
                }
            }
        }

        return output;
    }

    internal static double[,,] ResizeRgb(double[,,] source, int height, int width)
    {
        height = Math.Max(1, height);
        width = Math.Max(1, width);
        if (height == source.GetLength(1) && width == source.GetLength(2))
        {
            return (double[,,])source.Clone();
        }

        var output = new double[source.GetLength(0), height, width];
        for (var channel = 0; channel < source.GetLength(0); channel++)
        {
            for (var row = 0; row < height; row++)
            {
                var sourceRow = height == 1
                    ? 0
                    : (int)Math.Round(row * (source.GetLength(1) - 1.0) / (height - 1.0));
                for (var column = 0; column < width; column++)
                {
                    var sourceColumn = width == 1
                        ? 0
                        : (int)Math.Round(column * (source.GetLength(2) - 1.0) / (width - 1.0));
                    output[channel, row, column] = source[channel, sourceRow, sourceColumn];
                }
            }
        }

        return output;
    }

    public static double[,,] ReflectPad(double[,,] source, int padding)
    {
        var output = new double[source.GetLength(0), source.GetLength(1) + (2 * padding), source.GetLength(2) + (2 * padding)];
        for (var channel = 0; channel < output.GetLength(0); channel++)
        {
            for (var row = 0; row < output.GetLength(1); row++)
            {
                var sourceY = ReflectIndex(row - padding, source.GetLength(1));
                for (var column = 0; column < output.GetLength(2); column++)
                {
                    var sourceX = ReflectIndex(column - padding, source.GetLength(2));
                    output[channel, row, column] = source[channel, sourceY, sourceX];
                }
            }
        }

        return output;
    }

    private static int ReflectIndex(int index, int size)
    {
        if (size <= 1)
        {
            return 0;
        }

        var period = (2 * size) - 2;
        index %= period;
        if (index < 0)
        {
            index += period;
        }

        return index < size ? index : period - index;
    }

    private static double[,] SliceChannel(double[,,] source, int channel)
    {
        var output = new double[source.GetLength(1), source.GetLength(2)];
        for (var row = 0; row < output.GetLength(0); row++)
        {
            for (var column = 0; column < output.GetLength(1); column++)
            {
                output[row, column] = source[channel, row, column];
            }
        }

        return output;
    }

    private static void CopyChannel(double[,,] destination, int channel, double[,] source)
    {
        for (var row = 0; row < source.GetLength(0); row++)
        {
            for (var column = 0; column < source.GetLength(1); column++)
            {
                destination[channel, row, column] = source[row, column];
            }
        }
    }

    private static double Bilinear(double[,] source, double y, double x)
    {
        var y0 = Math.Clamp((int)Math.Floor(y), 0, source.GetLength(0) - 1);
        var x0 = Math.Clamp((int)Math.Floor(x), 0, source.GetLength(1) - 1);
        var y1 = Math.Min(y0 + 1, source.GetLength(0) - 1);
        var x1 = Math.Min(x0 + 1, source.GetLength(1) - 1);
        var fy = y - y0;
        var fx = x - x0;
        return ((1 - fy) * (((1 - fx) * source[y0, x0]) + (fx * source[y0, x1])))
            + (fy * (((1 - fx) * source[y1, x0]) + (fx * source[y1, x1])));
    }

    private static double Bilinear(double[,,] source, int component, double y, double x)
    {
        var y0 = Math.Clamp((int)Math.Floor(y), 0, source.GetLength(1) - 1);
        var x0 = Math.Clamp((int)Math.Floor(x), 0, source.GetLength(2) - 1);
        var y1 = Math.Min(y0 + 1, source.GetLength(1) - 1);
        var x1 = Math.Min(x0 + 1, source.GetLength(2) - 1);
        var fy = y - y0;
        var fx = x - x0;
        return ((1 - fy) * (((1 - fx) * source[component, y0, x0]) + (fx * source[component, y0, x1])))
            + (fy * (((1 - fx) * source[component, y1, x0]) + (fx * source[component, y1, x1])));
    }

    private static double BilinearWithZeroPadding(double[,] source, double y, double x)
    {
        var y0 = (int)Math.Floor(y);
        var x0 = (int)Math.Floor(x);
        var fy = y - y0;
        var fx = x - x0;
        double Value(int row, int column) => row >= 0 && row < source.GetLength(0) && column >= 0 && column < source.GetLength(1)
            ? source[row, column]
            : 0;
        return ((1 - fy) * (((1 - fx) * Value(y0, x0)) + (fx * Value(y0, x0 + 1))))
            + (fy * (((1 - fx) * Value(y0 + 1, x0)) + (fx * Value(y0 + 1, x0 + 1))));
    }

    private static void FillPolynomialFeatures(double[,] destination, int row, double x, double y, int degree)
    {
        var feature = 0;
        for (var order = 0; order <= degree; order++)
        {
            for (var xPower = 0; xPower <= order; xPower++)
            {
                destination[row, feature++] = Math.Pow(x, xPower) * Math.Pow(y, order - xPower);
            }
        }
    }

    private static void FillPolynomialFeatures(double[] destination, double x, double y, int degree)
    {
        var feature = 0;
        for (var order = 0; order <= degree; order++)
        {
            for (var xPower = 0; xPower <= order; xPower++)
            {
                destination[feature++] = Math.Pow(x, xPower) * Math.Pow(y, order - xPower);
            }
        }
    }

    private static (double[] Values, double[,] Vectors) SymmetricEigen(double[,] source)
    {
        var size = source.GetLength(0);
        var matrix = (double[,])source.Clone();
        var vectors = new double[size, size];
        for (var index = 0; index < size; index++)
        {
            vectors[index, index] = 1;
        }

        // Cyclic Jacobi visits each pair once per sweep, avoiding a full pivot search at every rotation.
        for (var sweep = 0; sweep < AnalysisResourceLimits.MaximumPsfEigenSweeps; sweep++)
        {
            var rotated = false;
            for (var p = 0; p < size; p++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                for (var q = p + 1; q < size; q++)
                {
                    if (Math.Abs(matrix[p, q]) <= 1e-14) continue;
                    rotated = true;
                    var angle = 0.5 * Math.Atan2(2 * matrix[p, q], matrix[q, q] - matrix[p, p]);
                    var sine = Math.Sin(angle);
                    var cosine = Math.Cos(angle);
                    for (var index = 0; index < size; index++)
                    {
                        if (index != p && index != q)
                        {
                            var left = matrix[index, p];
                            var right = matrix[index, q];
                            matrix[index, p] = matrix[p, index] = (cosine * left) - (sine * right);
                            matrix[index, q] = matrix[q, index] = (sine * left) + (cosine * right);
                        }

                        var vectorP = vectors[index, p];
                        var vectorQ = vectors[index, q];
                        vectors[index, p] = (cosine * vectorP) - (sine * vectorQ);
                        vectors[index, q] = (sine * vectorP) + (cosine * vectorQ);
                    }

                    var app = matrix[p, p];
                    var aqq = matrix[q, q];
                    var apq = matrix[p, q];
                    matrix[p, p] = (cosine * cosine * app) - (2 * sine * cosine * apq) + (sine * sine * aqq);
                    matrix[q, q] = (sine * sine * app) + (2 * sine * cosine * apq) + (cosine * cosine * aqq);
                    matrix[p, q] = matrix[q, p] = 0;
                }
            }
            if (!rotated) break;
            if (sweep == AnalysisResourceLimits.MaximumPsfEigenSweeps - 1)
                throw new AnalysisDataUnavailableException("EigenPSF Basis", "the symmetric eigensolver did not converge");
        }

        var order = Enumerable.Range(0, size).OrderByDescending(index => matrix[index, index]).ToArray();
        var values = order.Select(index => matrix[index, index]).ToArray();
        var sortedVectors = new double[size, size];
        for (var column = 0; column < size; column++)
        {
            for (var row = 0; row < size; row++)
            {
                sortedVectors[row, column] = vectors[row, order[column]];
            }
        }

        return (values, sortedVectors);
    }

    private static double Dot(IReadOnlyList<double> left, IReadOnlyList<double> right)
    {
        var value = 0.0;
        for (var index = 0; index < left.Count; index++)
        {
            value += left[index] * right[index];
        }

        return value;
    }
}
