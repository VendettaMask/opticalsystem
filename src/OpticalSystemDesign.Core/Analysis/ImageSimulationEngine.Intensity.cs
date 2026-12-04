using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public sealed record PsfIntensityConvolutionResult(
    double[,] Values,
    int CorrectedKernelCount,
    double MaximumNegativeMass);

public static partial class ImageSimulationEngine
{
    /// <summary>
    /// Reconstructs a local intensity PSF for each contributing source pixel,
    /// takes its nonnegative part and normalizes the complete kernel before
    /// scattering power into the finite image. Boundary losses are retained.
    /// Signed eigenvectors remain valid in the separate linear convolution API.
    /// </summary>
    public static PsfIntensityConvolutionResult ConvolvePsfIntensity(
        double[,] source,
        IReadOnlyList<double[,]> eigenPsfs,
        double[,,] coefficientMaps,
        double[,] meanPsf) => ConvolvePsfIntensity(source, eigenPsfs, coefficientMaps, meanPsf, angularRaster: false);

    internal static PsfIntensityConvolutionResult ConvolvePsfIntensity(
        double[,] source,
        IReadOnlyList<double[,]> eigenPsfs,
        double[,,] coefficientMaps,
        double[,] meanPsf,
        bool angularRaster)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(eigenPsfs);
        ArgumentNullException.ThrowIfNull(coefficientMaps);
        ArgumentNullException.ThrowIfNull(meanPsf);
        var height = source.GetLength(0);
        var width = source.GetLength(1);
        var kernelHeight = meanPsf.GetLength(0);
        var kernelWidth = meanPsf.GetLength(1);
        if (coefficientMaps.GetLength(0) != eigenPsfs.Count
            || coefficientMaps.GetLength(1) != height || coefficientMaps.GetLength(2) != width
            || eigenPsfs.Any(psf => psf.GetLength(0) != kernelHeight || psf.GetLength(1) != kernelWidth))
            throw new ArgumentException("Intensity PSF components and coefficient maps must have matching dimensions.");
        // Component reconstruction plus the mean and normalized scatter passes.
        AnalysisResourceLimits.ValidateIntensityWork(width, height, kernelWidth, kernelHeight, eigenPsfs.Count);
        var anchorX = PsfCenterColumn(kernelWidth, angularRaster);
        using var progress = ComputationProgress.BeginPhase(ComputationStage.Convolution, height);
        if (AnalysisGpuSession.Current is { } gpu && meanPsf.Length <= 4096
            && HasDenseConvolutionWork(source, meanPsf.Length * (1 + eigenPsfs.Count)))
        {
            var bytes = sizeof(double) * (4L * source.Length + coefficientMaps.LongLength + (1L + eigenPsfs.Count) * meanPsf.Length);
            PsfIntensityConvolutionResult? accelerated = null;
            if (gpu.TryExecute(bytes, device => accelerated = device.Convolve(source, eigenPsfs, coefficientMaps, meanPsf, anchorX)))
            {
                progress.Complete();
                return accelerated!;
            }
        }
        var output = new double[height, width];
        // Kernels are reconstructed in row-major order. Only identically zero taps in the
        // mean AND every component can be omitted, including at interpolated fields.
        var taps = new List<(int X, int Y)>();
        for (var y = 0; y < kernelHeight; y++)
            for (var x = 0; x < kernelWidth; x++)
                if (meanPsf[y, x] != 0 || eigenPsfs.Any(psf => psf[y, x] != 0)) taps.Add((x, y));
        var positions = taps.ToArray();
        var mean = positions.Select(t => meanPsf[t.Y, t.X]).ToArray();
        var basis = eigenPsfs.Select(psf => positions.Select(t => psf[t.Y, t.X]).ToArray()).ToArray();
        var kernel = new double[mean.Length];
        var anchorY = (kernelHeight - 1) / 2;
        var corrected = 0;
        var maximumNegativeMass = 0.0;
        for (var sourceY = 0; sourceY < height; sourceY++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var sourceX = 0; sourceX < width; sourceX++)
            {
                if ((sourceX & 31) == 0) ComputationCancellation.ThrowIfCancellationRequested();
                var sourcePower = source[sourceY, sourceX];
                if (!double.IsFinite(sourcePower) || sourcePower < 0)
                    throw new ArgumentException("Source intensity must be finite and nonnegative.", nameof(source));
                if (sourcePower == 0) continue;
                mean.CopyTo(kernel, 0);
                for (var component = 0; component < basis.Length; component++)
                {
                    var weight = coefficientMaps[component, sourceY, sourceX];
                    if (!double.IsFinite(weight)) throw InvalidIntensityPsf();
                    var values = basis[component];
                    for (var tap = 0; tap < kernel.Length; tap++) kernel[tap] += weight * values[tap];
                }
                var positiveMass = 0.0;
                var negativeMass = 0.0;
                foreach (var value in kernel)
                {
                    if (value > 0) positiveMass += value;
                    else negativeMass -= value;
                }
                if (!double.IsFinite(positiveMass) || positiveMass <= 0 || !double.IsFinite(negativeMass))
                    throw InvalidIntensityPsf();
                // Count material corrections separately from floating-point cancellation.
                if (negativeMass > 1e-12) corrected++;
                maximumNegativeMass = Math.Max(maximumNegativeMass, negativeMass);
                for (var tap = 0; tap < kernel.Length; tap++)
                {
                    if (kernel[tap] <= 0) continue;
                    var targetY = sourceY + positions[tap].Y - anchorY;
                    var targetX = sourceX + positions[tap].X - anchorX;
                    if ((uint)targetX < (uint)width && (uint)targetY < (uint)height)
                        output[targetY, targetX] += sourcePower * (kernel[tap] / positiveMass);
                }
            }
            progress.CompleteOne();
        }
        return new PsfIntensityConvolutionResult(output, corrected, maximumNegativeMass);
    }

    // The scalar scatter skips dark pixels, whereas the device gathers across all outputs.
    private static bool HasDenseConvolutionWork(double[,] source, int termsPerPixel)
    {
        var required = Math.Max((source.Length + 15) / 16, (1_000_000L + termsPerPixel - 1) / termsPerPixel);
        if (source.Length < required) return false;
        for (var y = 0; y < source.GetLength(0); y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (var x = 0; x < source.GetLength(1); x++)
                if (source[y, x] != 0 && --required == 0) return true;
        }
        return false;
    }

    internal static AnalysisDataUnavailableException InvalidIntensityPsf() => new(
        "Image Simulation PSF", "a finite reconstructed PSF with positive power is required");
}
