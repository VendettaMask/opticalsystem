using System.Numerics;
using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.Analysis.MetalNative;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    internal sealed class SpectrumPlane(Complex[,] pupil, double normalization, int imageSize)
    {
        internal readonly Complex[,] Pupil = pupil;
        internal readonly double Normalization = normalization;
        internal readonly double[,] Image = new double[imageSize, imageSize];
        internal (Complex[] Tangential, Complex[] Sagittal) Axes;
    }

    // Bound retained complex pupils and per-command buffers independently
    // of the number of fields or wavelengths in the prescription.
    internal static int SpectrumCapacity(int width, int n, bool axes)
    {
        if (width < (axes ? 128 : 64) || width > 512 || n != 2 * width || !BitOperations.IsPow2(width)
            || AnalysisGpuSession.Current is not { } session || !AnalysisGpuSession.IsAppleSilicon
            || n <= 128 && !AnalysisGpuSession.DeviceInitialized || !session.SupportsPupilTransforms) return 0;
        long plane = PlaneBytes(width, n, axes);
        return (int)Math.Min(12, ((64L << 20) - 16L * n) / plane);
    }

    // Keep the minimum number of submissions, then prefer whole fields
    // and avoid a final single transform where a balanced split fits.
    internal static int SpectrumGroupSize(int remaining, int capacity, int perField)
    {
        if (remaining <= capacity || capacity == 1 || PreviousSchedule.Value) return Math.Min(remaining, capacity);
        int groups = (remaining + capacity - 1) / capacity;
        int balanced = (remaining + groups - 1) / groups;
        int whole = ((balanced + perField - 1) / perField) * perField;
        return remaining % perField == 0 && whole <= capacity ? whole : balanced;
    }

    private static long PlaneBytes(int width, int n, bool axes) =>
        16L * width * width + (axes ? 16L * width * n : 16L * width * n + 8L * n * n);

    internal static bool TrySpectrum(IReadOnlyList<SpectrumPlane> planes, int n, bool axes)
    {
        var session = AnalysisGpuSession.Current;
        if (session is null || planes.Count == 0) return false;
        int width = planes[0].Pupil.GetLength(0);
        if (planes.Count > SpectrumCapacity(width, n, axes)
            || planes.Any(p => p.Pupil.GetLength(0) != width || p.Pupil.GetLength(1) != width
                || p.Image.GetLength(0) != (axes ? 0 : n))) return false;
        long bytes = planes.Count * PlaneBytes(width, n, axes) + 16L * n;
        void RunBatch(IAnalysisDevice device) => ((MetalAnalysisDevice)device).Spectrum(planes, width, n, axes);
        return n <= 256 ? session.TrySmallPupilWork(bytes, RunBatch) : session.TryExecute(bytes, RunBatch);
    }

    private void Spectrum(IReadOnlyList<SpectrumPlane> planes, int width, int n, bool axes)
    {
        var token = ComputationCancellation.Current;
        int count = planes.Count;
        int stride = axes ? 2 * width * n : n * n;
        using var input = new Buffer<ComplexPair>(_device, count * width * width);
        using var scratch = axes ? null : new Buffer<ComplexPair>(_device, count * width * n);
        using var power = new Buffer<Pair>(_device, count * stride);
        using var roots = new Buffer<ComplexPair>(_device, n);
        var energies = new double[count];
        // The planes own disjoint slices. Keep every per-plane sum serial,
        // including the energy checks and both complex MTF axes.
        // A 2-D PSF already scans the full image again during composition.
        // Avoid two short thread-pool joins for each individual field.
        int minimumCells = axes ? 131072 : 1_000_000;
        void ForPlanes(int cells, Action<int> run)
        {
            if (count < 2 || PreviousSchedule.Value || Environment.ProcessorCount < 2 || (long)count * cells < minimumCells)
            {
                for (int i = 0; i < count; ++i) run(i);
                return;
            }
            try
            {
                Parallel.For(0, count, new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount),
                    CancellationToken = token
                }, run);
            }
            catch (AggregateException error)
            {
                token.ThrowIfCancellationRequested();
                var failed = error.Flatten().InnerExceptions;
                if (failed.All(e => e is RetryOnCpu or OutOfMemoryException or MetalException))
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(
                        failed.FirstOrDefault(e => e is MetalException) ?? failed[0]);
                throw;
            }
        }
        ForPlanes(width * width, i => energies[i] = Prepare(planes[i].Pupil, n, input, roots, token, i));

        token.ThrowIfCancellationRequested();
        var command = StartCommand(_queue);
        int stages = BitOperations.Log2((uint)n), threads = Math.Min(256, n / 2);
        void Pass(int mode, int rows, nint source, nint destination) =>
            Encode(command, _fft, new(n, stages, width, rows, Components: mode),
                count * rows, threads, n * 16, source, destination, roots.Handle);

        if (axes) Pass(3, 2 * width, input.Handle, power.Handle);
        else
        {
            Pass(1, width, input.Handle, scratch!.Handle);
            Pass(2, n, scratch.Handle, power.Handle);
        }
        Complete(command);
        ForPlanes(stride, i =>
        {
            var slice = power.Values.Slice(i * stride, stride);
            var plane = planes[i];
            if (axes) plane.Axes = ReadAxes(slice, width, n, energies[i], token);
            else ReadImage(slice, plane.Image, plane.Normalization, energies[i], token);
        });
        token.ThrowIfCancellationRequested();
        // Publish hardware evidence only after every plane has passed.
        if (PsfObserver.Value is { } observe)
        {
            observe(PsfStep.SpectrumCommand);
            for (int i = 0; i < count; i++) observe(axes ? PsfStep.AxesVerified : PsfStep.Verified);
        }
    }
}
