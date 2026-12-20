using System.Collections;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

/// <summary>A complete row-major scalar PSF with identical X and Y axes.
/// The workbench can copy these values into its final points in one pass.</summary>
public sealed class PsfIntensityRaster : IReadOnlyList<AnalysisPoint>
{
    // A bilinear spectral sample reads up to four image values. This work
    // amortizes row scheduling earlier than linear buffer packing/readback.
    private const int ParallelSampleThreshold = 512 * 512;
    private readonly double[] _axis;
    private readonly double[] _pixels;

    private PsfIntensityRaster(double[] axis, double[] pixels) => (_axis, _pixels) = (axis, pixels);

    public int Count => _pixels.Length;
    public ReadOnlySpan<double> Axis => _axis;
    public ReadOnlySpan<double> Pixels => _pixels;
    public AnalysisPoint this[int index] => new(_axis[index % _axis.Length], _axis[index / _axis.Length], Value: _pixels[index]);
    public IEnumerator<AnalysisPoint> GetEnumerator()
    {
        for (int i = 0; i < Count; ++i) yield return this[i];
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // Materialize large workbench images in disjoint, contiguous row ranges.
    // Do not put per-pixel tasks on the pool or retain the caller's delegate.
    public void CopyRowRanges(Action<int, int> copy)
    {
        // Each worker must have at least 32K complete result objects to
        // construct. Smaller views stay on the caller's thread.
        int workers = Math.Min(Math.Min(4, Environment.ProcessorCount), Count / 32768);
        if (!MetalAnalysisDevice.UseCurrentSchedule || workers < 2)
        {
            copy(0, _axis.Length);
            return;
        }
        Parallel.For(0, workers, new ParallelOptions
        {
            MaxDegreeOfParallelism = workers,
            CancellationToken = ComputationCancellation.Current
        }, i => copy(i * _axis.Length / workers, (i + 1) * _axis.Length / workers));
    }

    // Same endpoint tolerance, floor, periodic Nyquist neighbor and operation
    // order as PsfAnalysis.BilinearSample for a full (uncropped) Fourier grid.
    // In particular, do not snap a nearly integral physical coordinate.
    private readonly record struct Tap(int First, int Next, double Fraction)
    {
        internal static Tap At(double coordinate, double pitch, int size)
        {
            var index = coordinate / pitch + size / 2;
            var roundoff = 1e-12 * size;
            if (index < -roundoff || index > size + roundoff) return new(-1, -1, 0);
            index = Math.Clamp(index, 0, size);
            int floor = (int)Math.Floor(index);
            int first = floor % size;
            return new(first, (first + 1) % size, index - floor);
        }
    }

    private readonly record struct Band(double[,] Values, Tap[] Taps, double Weight)
    {
        // Sweep one pair of source rows at a time. Preserve the same arithmetic
        // for fractional coordinates and never snap a nearly integral tap.
        internal void Accumulate(int row, Span<double> sums)
        {
            var y = Taps[row];
            if (y.First < 0) return;
            int n = sums.Length;
            var top = System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref Values[y.First, 0], n);
            var bottom = System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref Values[y.Next, 0], n);
            for (int i = 0; i < n; i++)
            {
                var x = Taps[i];
                if (x.First < 0) continue;
                double a = top[x.First] * (1 - x.Fraction) + top[x.Next] * x.Fraction;
                double b = bottom[x.First] * (1 - x.Fraction) + bottom[x.Next] * x.Fraction;
                sums[i] += Weight * (a * (1 - y.Fraction) + b * y.Fraction) / 100.0;
            }
        }

        internal double Sample(int row, int column)
        {
            var x = Taps[column];
            var y = Taps[row];
            if (x.First < 0 || y.First < 0) return 0;
            var top = Values[y.First, x.First] * (1 - x.Fraction) + Values[y.First, x.Next] * x.Fraction;
            var bottom = Values[y.Next, x.First] * (1 - x.Fraction) + Values[y.Next, x.Next] * x.Fraction;
            return top * (1 - y.Fraction) + bottom * y.Fraction;
        }
    }

    internal static PsfIntensityRaster Compose((Wavelength Wavelength, PsfResult Result)[] results,
        int size, int display, double spacing, bool useWeights, double totalWeight, double idealPeak,
        bool normalize, bool logarithmic, out double centerValue, out double peak, out double windowPeak)
    {
        int center = (size - 1) / 2, offset = (size - display) / 2;
        var bands = new Band[results.Length];
        for (int k = 0; k < results.Length; k++)
        {
            var (wave, source) = results[k];
            var taps = new Tap[size];
            for (int i = 0; i < size; i++)
                taps[i] = Tap.At((i - center) * spacing, source.SampleSpacingMicrometers, size);
            bands[k] = new(source.Values, taps, useWeights ? wave.Weight : 1);
        }

        // Scan the whole image for the reference peak, including pixels
        // outside the requested display. Retain only the displayed samples.
        var pixels = new double[checked(display * display)];
        var rowPeaks = new double[size];
        double central = 0;
        bool sweep = MetalAnalysisDevice.UseCurrentSchedule && bands.Length > 1 && size <= 1024
            && bands.All(b => b.Values.GetLength(0) == size && b.Values.GetLength(1) == size);
        void ComposeRow(int y)
        {
            if ((y & 15) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            int row = y - offset;
            double rowPeak = double.NaN;
            Span<double> sums = sweep ? stackalloc double[size] : default;
            if (sweep)
            {
                sums.Clear();
                foreach (ref readonly var band in bands.AsSpan()) band.Accumulate(y, sums);
            }
            for (int x = 0; x < size; ++x)
            {
                double sum = sweep ? sums[x] : 0;
                if (!sweep)
                    foreach (ref readonly var band in bands.AsSpan())
                        sum += band.Weight * band.Sample(y, x) / 100.0;
                double value = sum / totalWeight / idealPeak;
                if (value > rowPeak || double.IsNaN(rowPeak)) rowPeak = value;
                if (x == center && y == center) central = value;
                int column = x - offset;
                if ((uint)row < display && (uint)column < display) pixels[row * display + column] = value;
            }
            rowPeaks[y] = rowPeak;
        }

        // Each worker owns whole pixels, including all wavelengths in their
        // prescribed order. Reduce the peaks in the original row order.
        if (bands.Length > 1 && !MetalAnalysisDevice.PreviousSchedule.Value
            && (long)size * size * bands.Length >= ParallelSampleThreshold && Environment.ProcessorCount > 1)
            Parallel.For(0, size, new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount),
                CancellationToken = ComputationCancellation.Current
            }, ComposeRow);
        else
            for (int y = 0; y < size; y++) ComposeRow(y);
        centerValue = central;
        double maximum = double.NaN;
        foreach (double value in rowPeaks)
            if (value > maximum || double.IsNaN(maximum)) maximum = value;

        MetalAnalysisDevice.PsfObserver.Value?.Invoke(MetalAnalysisDevice.PsfStep.Points);
        bool scale = normalize && maximum > 0;
        peak = scale ? 1 : maximum;
        if (scale) centerValue /= maximum;
        var axis = new double[display];
        for (int i = 0; i < display; i++) axis[i] = (i + offset - center) * spacing;
        windowPeak = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            if ((i & 16383) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            double v = scale ? pixels[i] / maximum : pixels[i];
            windowPeak = Math.Max(windowPeak, v);
            pixels[i] = logarithmic ? 10 * Math.Log10(Math.Max(1e-12, v)) : v;
        }
        return new(axis, pixels);
    }
}
