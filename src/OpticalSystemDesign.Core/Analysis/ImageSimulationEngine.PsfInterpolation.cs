using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

public static partial class ImageSimulationEngine
{
    // The afocal field extends to the outer edges of the active pixels, as in
    // GenerateDistortionGrid. Padding never changes a source sample's field.
    internal static double SampledFieldPosition(double pixel, int activeSize, int nodes, bool atEdges)
    {
        var coordinate = atEdges
            ? (pixel + .5) * (nodes - 1d) / activeSize
            : activeSize == 1 ? 0 : pixel * (nodes - 1d) / (activeSize - 1);
        return Math.Max(0, Math.Min(nodes - 1d, coordinate));
    }

    // Inverse effective number of illuminated bins, independent of exposure.
    // The square root is the RMS gain of a normalized intensity kernel.
    internal static double[,] PsfConcentration(double[,] kernels, int rows, int columns)
    {
        var values = new double[rows, columns];
        for (int field = 0; field < kernels.GetLength(0); field++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            double mass = 0, energy = 0;
            for (int tap = 0; tap < kernels.GetLength(1); tap++)
            {
                var power = kernels[field, tap];
                mass += power;
                energy += power * power;
            }
            if (mass <= 0 || !double.IsFinite(energy)) throw InvalidIntensityPsf();
            values[field / columns, field % columns] = Math.Min(1, energy / (mass * mass));
        }
        return values;
    }

    // Formal image synthesis retains every sampled PSF. A source pixel uses at
    // most four neighbouring kernels, without a low-rank fit or negative clipping.
    internal static PsfIntensityConvolutionResult ConvolveSampledPsfGrid(
        double[,] source, double[,] samples, int rows, int columns, int size,
        int padding = 0, bool angularRaster = false, bool fieldsAtEdges = false, bool includeHalo = false)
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
        // Half-open runs of nonzero taps, in the original row-major order.
        // A gap is skipped only when it is dark at every sampled field.
        var runs = new List<(int Row, int First, int End)>();
        int occupiedCount = 0, first = -1;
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
            int column = tap % size;
            if (occupied)
            {
                occupiedCount++;
                if (first < 0) first = column;
            }
            if (first >= 0 && (!occupied || column == size - 1))
            {
                runs.Add((tap / size, first, occupied ? size : column));
                first = -1;
            }
        }
        if (masses.Any(m => !double.IsFinite(m) || m <= 0)) throw InvalidIntensityPsf();
        var anchorX = PsfCenterColumn(size, angularRaster);
        // Retain the next convolved cell for a fractional edge intercept.
        // The extra output cells never extend the object or its field grid.
        int halo = includeHalo ? 1 : 0;
        int resultWidth = width + 2 * halo, resultHeight = height + 2 * halo;
        using var progress = ComputationProgress.BeginPhase(ComputationStage.Convolution, height);
        if (AnalysisGpuSession.Current is { } gpu && size * size <= 4096
            && occupiedCount * 4 >= size * size && HasDenseConvolutionWork(source, occupiedCount * 4))
        {
            var bytes = sizeof(double) * (4L * resultWidth * resultHeight + samples.LongLength + masses.Length);
            PsfIntensityConvolutionResult? accelerated = null;
            if (gpu.TryExecute(bytes, device => accelerated = device.ConvolveSampledGrid(
                PadChannel(source, halo), samples, masses, rows, columns, size, padding + halo, anchorX, fieldsAtEdges)))
            {
                progress.Complete();
                return accelerated!;
            }
        }

        var result = new double[resultHeight, resultWidth];
        var activeWidth = width - 2 * padding;
        var activeHeight = height - 2 * padding;
        for (var y = 0; y < height; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var v = SampledFieldPosition(y - padding, activeHeight, rows, fieldsAtEdges);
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
                var u = SampledFieldPosition(x - padding, activeWidth, columns, fieldsAtEdges);
                var left = Math.Min((int)u, Math.Max(0, columns - 2));
                var right = Math.Min(left + 1, columns - 1);
                var fx = u - left;
                int a = top * columns + left, b = top * columns + right;
                int c = bottom * columns + left, d = bottom * columns + right;
                double wa = (1 - fx) * (1 - fy), wb = fx * (1 - fy);
                double wc = (1 - fx) * fy, wd = fx * fy;
                // Normalize the complete physical kernel before finite-window
                // losses. Interpolation is linear, so its mass needs four values,
                // not an additional reconstruction of every kernel tap.
                double mass = wa * masses[a] + wb * masses[b] + wc * masses[c] + wd * masses[d];
                int originX = x + halo - anchorX, originY = y + halo - (size - 1) / 2;
                foreach (var run in runs)
                {
                    int targetY = originY + run.Row;
                    if ((uint)targetY >= (uint)resultHeight) continue;
                    int end = Math.Min(run.End, resultWidth - originX);
                    for (int dx = Math.Max(run.First, -originX); dx < end; dx++)
                    {
                        int tap = run.Row * size + dx;
                        double value = wa * samples[a, tap] + wb * samples[b, tap]
                            + wc * samples[c, tap] + wd * samples[d, tap];
                        result[targetY, originX + dx] += power * (value / mass);
                    }
                }
            }
            progress.CompleteOne();
        }
        return new(result, 0, 0);
    }
}
