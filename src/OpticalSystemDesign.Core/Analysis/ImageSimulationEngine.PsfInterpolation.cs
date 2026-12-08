using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public static partial class ImageSimulationEngine
{
    // Formal image synthesis retains every sampled PSF. A source pixel uses at
    // most four neighbouring kernels, without a low-rank fit or negative clipping.
    internal static PsfIntensityConvolutionResult ConvolveSampledPsfGrid(
        double[,] source, double[,] samples, int rows, int columns, int size,
        int padding = 0, bool angularRaster = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(samples);
        var height = source.GetLength(0);
        var width = source.GetLength(1);
        if (rows < 1 || columns < 1 || size < 1 || samples.GetLength(0) != checked(rows * columns)
            || samples.GetLength(1) != checked(size * size)
            || samples.LongLength > AnalysisResourceLimits.MaximumAggregateGridCells
            || padding < 0 || 2L * padding >= Math.Min(width, height))
            throw new ArgumentException("The sampled PSF grid, source and guard band must have valid dimensions.");
        AnalysisResourceLimits.ValidateSampledPsfWork(width, height, size, rows, columns);
        var masses = new double[samples.GetLength(0)];
        var taps = new List<int>();
        for (var tap = 0; tap < samples.GetLength(1); tap++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var occupied = false;
            for (var field = 0; field < masses.Length; field++)
            {
                var value = samples[field, tap];
                if (!double.IsFinite(value) || value < 0) throw InvalidIntensityPsf();
                masses[field] += value;
                occupied |= value > 0;
            }
            if (occupied) taps.Add(tap);
        }
        if (masses.Any(m => !double.IsFinite(m) || m <= 0)) throw InvalidIntensityPsf();
        var anchorX = PsfCenterColumn(size, angularRaster);
        using var progress = ComputationProgress.BeginPhase(ComputationStage.Convolution, height);
        if (AnalysisGpuSession.Current is { } gpu && size * size <= 4096
            && taps.Count * 4 >= size * size && HasDenseConvolutionWork(source, taps.Count * 4))
        {
            var bytes = sizeof(double) * (4L * source.Length + samples.LongLength + masses.Length);
            PsfIntensityConvolutionResult? accelerated = null;
            if (gpu.TryExecute(bytes, device => accelerated = device.ConvolveSampledGrid(
                source, samples, masses, rows, columns, size, padding, anchorX)))
            {
                progress.Complete();
                return accelerated!;
            }
        }

        var result = new double[height, width];
        var activeWidth = width - 2 * padding;
        var activeHeight = height - 2 * padding;
        var fieldIndices = new int[4];
        var weights = new double[4];
        for (var y = 0; y < height; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var v = activeHeight == 1 ? 0 : Math.Clamp((y - padding) * (rows - 1d) / (activeHeight - 1), 0, rows - 1);
            var top = Math.Min((int)v, Math.Max(0, rows - 2));
            var bottom = Math.Min(top + 1, rows - 1);
            var fy = v - top;
            for (var x = 0; x < width; x++)
            {
                if ((x & 31) == 0) ComputationCancellation.ThrowIfCancellationRequested();
                var power = source[y, x];
                if (!double.IsFinite(power) || power < 0)
                    throw new ArgumentException("Source intensity must be finite and nonnegative.", nameof(source));
                if (power == 0) continue;
                var u = activeWidth == 1 ? 0 : Math.Clamp((x - padding) * (columns - 1d) / (activeWidth - 1), 0, columns - 1);
                var left = Math.Min((int)u, Math.Max(0, columns - 2));
                var right = Math.Min(left + 1, columns - 1);
                var fx = u - left;
                fieldIndices[0] = top * columns + left; fieldIndices[1] = top * columns + right;
                fieldIndices[2] = bottom * columns + left; fieldIndices[3] = bottom * columns + right;
                weights[0] = (1 - fx) * (1 - fy); weights[1] = fx * (1 - fy);
                weights[2] = (1 - fx) * fy; weights[3] = fx * fy;
                // Normalize the complete physical kernel before finite-window
                // losses. Interpolation is linear, so its mass needs four values,
                // not an additional reconstruction of every kernel tap.
                double mass = 0;
                for (var k = 0; k < 4; k++) mass += weights[k] * masses[fieldIndices[k]];
                foreach (var tap in taps)
                {
                    double value = 0;
                    for (var k = 0; k < 4; k++) value += weights[k] * samples[fieldIndices[k], tap];
                    var targetX = x + tap % size - anchorX;
                    var targetY = y + tap / size - (size - 1) / 2;
                    if ((uint)targetX < (uint)width && (uint)targetY < (uint)height)
                        result[targetY, targetX] += power * (value / mass);
                }
            }
            progress.CompleteOne();
        }
        return new(result, 0, 0);
    }
}
