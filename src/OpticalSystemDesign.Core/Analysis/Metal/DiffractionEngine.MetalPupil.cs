using System.Buffers;
using System.Numerics;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

// Used synchronously within one spectrum plane. Keep the verified hits and
// original projection function, not a heap object per ray. No view is cached.
internal sealed class ProjectedPupil(IReadOnlyList<PupilSample> points, MetalAnalysisDevice.PupilHit[] hits,
    Func<int, double> phase, Func<int, WavefrontSample> materialize) : IReadOnlyList<WavefrontSample>
{
    internal readonly IReadOnlyList<PupilSample> Points = points;
    internal readonly MetalAnalysisDevice.PupilHit[] Hits = hits;
    internal readonly Func<int, double> Phase = phase;
    public int Count => Hits.Length;
    internal int Blocked
    {
        get
        {
            int count = 0;
            foreach (ref readonly var hit in Hits.AsSpan())
                if (hit.Intensity <= 0) count++;
            return count;
        }
    }
    public WavefrontSample this[int index] => materialize(index);
    public IEnumerator<WavefrontSample> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

public static partial class DiffractionEngine
{
    private readonly struct PupilWorkspace(int length, bool pooled) : IDisposable
    {
        internal readonly double[] Cells = pooled ? ArrayPool<double>.Shared.Rent(length) : new double[length];
        public void Dispose()
        {
            if (pooled) ArrayPool<double>.Shared.Return(Cells);
        }
    }

    // Fresh focal scalar grids only. Keep an ordered raster instead of two
    // dictionaries and several copies of every sample. Never edit the caller's
    // wavefront. Odd checkerboard neighbors are immutable in both passes.
    private static bool TryAssembleMetalPupil(WavefrontResult wavefront, PupilGridSpecification grid,
        bool launchPower, bool ignoreOpd, bool interpolate, bool interpolateAmplitude,
        out Complex[,] pupil, out FftPupilSampling sampling, out int count, out double ideal)
    {
        int n = grid.SampleCount;
        count = 0;
        ideal = 0;
        pupil = null!;
        sampling = null!;
        var projected = wavefront.Samples as ProjectedPupil;
        int length = n * n;
        using var powers = new PupilWorkspace(length, projected != null);
        using var phases = new PupilWorkspace(length, projected != null);
        var power = powers.Cells;
        var phase = phases.Cells;
        int Index(WavefrontSample sample) =>
            grid.RowIndex(sample.NormalizedPupilY) * n + grid.ColumnIndex(sample.NormalizedPupilX);
        int previous = -1, chief = -1;
        if (projected != null)
        {
            // Clear all support before reading a new plane. Phase is written
            // for every illuminated node and only read inside that support.
            Array.Clear(power, 0, length);
            for (int i = 0; i < projected.Count; i++)
            {
                if ((i & 4095) == 0) ComputationCancellation.ThrowIfCancellationRequested();
                var point = projected.Points[i];
                int row = grid.RowIndex(point.Y), col = grid.ColumnIndex(point.X);
                int j = row * n + col;
                if ((uint)row >= n || (uint)col >= n || j <= previous) return false;
                previous = j;
                ref readonly var hit = ref projected.Hits[i];
                if (hit.Intensity <= 0) continue;
                if (point.X == 0 && point.Y == 0) chief = j;
                double value = launchPower ? hit.Launch : hit.Intensity;
                double opd = projected.Phase(i);
                if (!(value > 0 && double.IsFinite(value) && double.IsFinite(opd))) return false;
                power[j] = value;
                phase[j] = ignoreOpd ? 0 : opd;
            }
            MetalAnalysisDevice.PsfObserver.Value?.Invoke(MetalAnalysisDevice.PsfStep.ProjectedPupil);
        }
        else foreach (var sample in wavefront.Samples)
        {
            int j = Index(sample);
            if (j <= previous || (uint)j >= length) return false;
            previous = j;
            if (sample.Intensity <= 0) continue;
            if (sample.NormalizedPupilX == 0 && sample.NormalizedPupilY == 0) chief = j;
            var value = launchPower ? sample.LaunchIntensity ?? sample.Intensity : sample.Intensity;
            if (!(value > 0 && double.IsFinite(value) && double.IsFinite(sample.OpdWaves))) return false;
            power[j] = value;
            phase[j] = ignoreOpd ? 0 : sample.OpdWaves;
        }

        int sourceSize = grid.SourceGrid?.SampleCount ?? n;
        interpolate &= sourceSize >= 32 && IsPowerOfTwo(sourceSize);
        int illuminated = 0;
        double total = 0;
        for (int j = 0; j < length; ++j)
        {
            if ((j & 4095) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            if (power[j] <= 0) continue;
            int x = j % n, y = j / n;
            if (interpolate && ((x + y) & 1) == 0 && x > 0 && x + 1 < n && y > 0 && y + 1 < n
                && power[j - 1] > 0 && power[j + 1] > 0 && power[j - n] > 0 && power[j + n] > 0)
            {
                if (interpolateAmplitude)
                {
                    double a = (Math.Sqrt(power[j - 1]) + Math.Sqrt(power[j + 1])
                        + Math.Sqrt(power[j - n]) + Math.Sqrt(power[j + n])) / 4;
                    power[j] = a * a;
                    if (!(power[j] > 0 && double.IsFinite(power[j]))) return false;
                }
                if (!ignoreOpd && j != chief)
                    phase[j] = (phase[j - 1] + phase[j + 1] + phase[j - n] + phase[j + n]) / 4;
            }
            total += power[j];
            illuminated++;
        }
        if (!double.IsFinite(total)) return false;
        var mean = illuminated > 0 ? total / illuminated : 0;
        pupil = new Complex[n, n];
        for (int j = 0; j < length; ++j)
        {
            if ((j & 4095) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            if (power[j] <= 0) continue;
            var amplitude = FieldAmplitudeFromPower(mean <= 1e-30 ? 0 : power[j] / mean);
            var value = Complex.FromPolarCoordinates(amplitude, -2 * Math.PI * phase[j]);
            pupil[j / n, j % n] = value;
            var magnitude = value.Magnitude;
            if (magnitude > 0) count++;
            ideal += magnitude;
        }
        sampling = projected is null
            ? FftPupilSampling.Assess(wavefront, grid, pupil, sample => phase[Index(sample)])
            : FftPupilSampling.AssessOrdered(pupil, phase);
        return true;
    }
}
