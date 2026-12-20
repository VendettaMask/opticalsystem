using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.Analysis.MetalNative;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    private readonly record struct IndexPair(int First, int Second);
    private readonly record struct Mass(Pair Positive, Pair Negative);

    private void RunTiles(nint pipeline, Parameters args, int terms, params ReadOnlySpan<nint> buffers)
    {
        int tile = Math.Max(1, 8_000_000 / terms);
        int count = args.Height * args.Width;
        for (int start = 0; start < count; start += tile)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            int length = Math.Min(tile, count - start);
            Run(_queue, pipeline, args with { First = start, Count = length }, (length + 127) / 128, 128, 0, buffers);
        }
        ComputationCancellation.ThrowIfCancellationRequested();
    }

    private static double[,] ReadOutput(Buffer<Pair> buffer, int height, int width)
    {
        var values = buffer.Values;
        var result = new double[height, width];
        for (int y = 0; y < height; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                double v = values[y * width + x].Value;
                if (!(v is >= 0 and <= 4)) throw new RetryOnCpu("Convolution output outside normalized range.");
                result[y, x] = v;
            }
        }
        return result;
    }

    private static double CheckPower(double power)
    {
        if (!double.IsFinite(power) || power < 0)
            throw new ArgumentException("Source intensity must be finite and nonnegative.", "source");
        if (power > 4) throw new RetryOnCpu("High dynamic range source.");
        return power;
    }

    public PsfIntensityConvolutionResult ConvolveSampledGrid(double[,] source, double[,] samples, double[] masses,
        int rows, int columns, int size, int padding, int anchorX, bool fieldsAtEdges)
    {
        int width = source.GetLength(1), height = source.GetLength(0);
        if (8L * (5L * source.Length + samples.LongLength + width + height) > MaximumWorkBytes)
            throw new RetryOnCpu("Sampled grid buffer limit.");
        using var kernels = new Buffer<Pair>(_device, samples.Length);
        using var axes = new Buffer<IndexPair>(_device, width + height);
        using var weights = new Buffer<Pair>(_device, source.Length * 4);
        using var output = new Buffer<Pair>(_device, source.Length);
        var values = kernels.Values;
        for (int i = 0; i < masses.Length; i++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (int j = 0; j < size * size; j++) values[i * size * size + j] = Pair.Split(samples[i, j]);
        }

        double[] Axis(int length, int nodes, int stride, Span<IndexPair> pairs)
        {
            var fractions = new double[length];
            for (int i = 0; i < length; i++)
            {
                double u = ImageSimulationEngine.SampledFieldPosition(i - padding, length - 2 * padding, nodes, fieldsAtEdges);
                int lo = Math.Min((int)u, Math.Max(0, nodes - 2));
                pairs[i] = new(lo * stride, Math.Min(lo + 1, nodes - 1) * stride);
                fractions[i] = u - lo;
            }
            return fractions;
        }

        var indices = axes.Values;
        var fx = Axis(width, columns, 1, indices[..width]);
        var fy = Axis(height, rows, columns, indices[width..]);
        var w = weights.Values;
        for (int y = 0; y < height; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var (top, bottom) = indices[width + y];
            for (int x = 0; x < width; x++)
            {
                var (left, right) = indices[x];
                int p = (y * width + x) * 4;
                double wa = (1 - fx[x]) * (1 - fy[y]), wb = fx[x] * (1 - fy[y]);
                double wc = (1 - fx[x]) * fy[y], wd = fx[x] * fy[y];
                // The CPU supplies exact field coordinates and the full kernel mass.
                double mass = wa * masses[top + left] + wb * masses[top + right]
                    + wc * masses[bottom + left] + wd * masses[bottom + right];
                double scale = CheckPower(source[y, x]) / mass;
                w[p] = Pair.Split(scale * wa);
                w[p + 1] = Pair.Split(scale * wb);
                w[p + 2] = Pair.Split(scale * wc);
                w[p + 3] = Pair.Split(scale * wd);
            }
        }
        RunTiles(_grid, new(width, height, size, size, anchorX), size * size * 4,
            weights.Handle, kernels.Handle, axes.Handle, output.Handle);
        return new(ReadOutput(output, height, width), 0, 0);
    }

    public PsfIntensityConvolutionResult Convolve(double[,] source, IReadOnlyList<double[,]> eigen,
        double[,,] coefficients, double[,] mean, int anchorX)
    {
        int width = source.GetLength(1), height = source.GetLength(0);
        int kh = mean.GetLength(0), kw = mean.GetLength(1);
        var positions = new List<(int X, int Y)>();
        for (int y = 0; y < kh; y++)
            for (int x = 0; x < kw; x++)
                if (mean[y, x] != 0 || eigen.Any(psf => psf[y, x] != 0)) positions.Add((x, y));
        int count = positions.Count;
        if (count == 0 || eigen.Count > 32
            || 8L * (4L * source.Length + coefficients.LongLength + (eigen.Count + 2L) * count) > MaximumWorkBytes)
            throw new RetryOnCpu("Basis size outside the supported range.");

        using var offsets = new Buffer<IndexPair>(_device, count);
        using var taps = new Buffer<Pair>(_device, count * (eigen.Count + 1));
        using var maps = new Buffer<Pair>(_device, coefficients.Length);
        using var masses = new Buffer<Mass>(_device, source.Length);
        using var scales = new Buffer<Pair>(_device, source.Length);
        using var output = new Buffer<Pair>(_device, source.Length);
        var indices = offsets.Values;
        var values = taps.Values;
        var weights = maps.Values;
        var norms = new double[1 + eigen.Count];
        for (int k = 0; k < count; k++)
        {
            var (x, y) = positions[k];
            indices[k] = new(x - anchorX, y - (kh - 1) / 2);
            for (int j = 0; j <= eigen.Count; j++)
            {
                double v = j == 0 ? mean[y, x] : eigen[j - 1][y, x];
                values[j * count + k] = Pair.Split(v);
                norms[j] += Math.Abs(v);
            }
        }
        for (int j = 0; j < eigen.Count; j++)
            for (int y = 0; y < height; y++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                    weights[(j * height + y) * width + x] = Pair.Split(coefficients[j, y, x]);
            }

        var args = new Parameters(width, height, count, Components: eigen.Count);
        int terms = count * (1 + eigen.Count);
        RunTiles(_normalize, args, terms, taps.Handle, maps.Handle, masses.Handle);
        var mass = masses.Values;
        var factors = scales.Values;
        int corrected = 0;
        double maximumNegative = 0;
        for (int y = 0; y < height; y++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                int p = y * width + x;
                double power = CheckPower(source[y, x]);
                if (power == 0) { factors[p] = default; continue; }
                double pos = mass[p].Positive.Value, neg = mass[p].Negative.Value;
                double norm = norms[0];
                for (int j = 0; j < eigen.Count; j++)
                    norm += Math.Abs(coefficients[j, y, x]) * norms[j + 1];
                // Cancellation, ambiguous correction counts and ill-conditioned
                // normalization must use the original scalar decisions.
                if (!(pos > 0 && neg >= 0 && norm <= 4 && norm <= 4 * pos)
                    || Math.Abs(neg - 1e-12) < 1e-13 * norm)
                    throw new RetryOnCpu("Uncertain signed PSF mass.");
                factors[p] = Pair.Split(power / pos);
                if (neg > 1e-12) corrected++;
                maximumNegative = Math.Max(maximumNegative, neg);
            }
        }
        RunTiles(_gather, args, terms, taps.Handle, maps.Handle, offsets.Handle, scales.Handle, output.Handle);
        return new(ReadOutput(output, height, width), corrected, maximumNegative);
    }
}
