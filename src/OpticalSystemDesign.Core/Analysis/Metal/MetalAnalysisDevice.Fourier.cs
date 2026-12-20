using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using OpticalSystemDesign.Core.Services;
using static OpticalSystemDesign.Core.Analysis.MetalNative;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    // Request-local evidence for scalar PSF and MTF. Only successfully
    // verified power passes count as hardware transforms.
    internal enum PsfStep { Pupil, Fourier, Readback, Verified, Image, Points, Ready, AxesVerified, SmallPupil, SmallAim,
        SpectrumCommand, ReusedLaunches, TraceCommand, CompletedBand, ProjectedPupil }
    internal static readonly AsyncLocal<Action<PsfStep>?> PsfObserver = new();

    private readonly record struct ComplexPair(Pair Real, Pair Imaginary)
    {
        internal static ComplexPair Split(Complex z) => new(Pair.Split(z.Real), Pair.Split(z.Imaginary));
    }

    private double Prepare(Complex[,] data, int n, Buffer<ComplexPair> input,
        Buffer<ComplexPair> twiddles, CancellationToken token, int index = 0)
    {
        if (index == 0) PrepareRoots(n, twiddles);
        var cells = MemoryMarshal.CreateSpan(ref data[0, 0], data.Length);
        var values = input.Values.Slice(checked(index * cells.Length), cells.Length);
        double energy = 0, magnitude = 0;
        for (int i = 0; i < cells.Length; i++)
        {
            if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
            var v = cells[i];
            values[i] = ComplexPair.Split(v);
            magnitude += Math.Abs(v.Real) + Math.Abs(v.Imaginary);
            energy += v.Real * v.Real + v.Imaginary * v.Imaginary;
        }
        if (magnitude > 1e6) throw new RetryOnCpu("FFT input magnitude exceeds the validated range.");
        return energy;
    }

    private void PrepareRoots(int n, Buffer<ComplexPair> twiddles)
    {
        if (n * 16 > Get(_device, Sel("maxThreadgroupMemoryLength")))
            throw new RetryOnCpu("FFT threadgroup memory limit.");
        var roots = twiddles.Values;
        for (int half = 1; half < n; half *= 2)
        {
            var root = Complex.FromPolarCoordinates(1, -Math.PI / half);
            var factor = Complex.One;
            for (int i = 0; i < half; i++)
            {
                roots[half + i] = ComplexPair.Split(factor);
                factor *= root;
            }
        }
    }

    private void Transform(int n, int rows, int width, int mode, nint input, nint output, nint roots, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Run(_queue, _fft, new(n, BitOperations.Log2((uint)n), width, Components: mode),
            rows, Math.Min(256, n / 2), n * 16, input, output, roots);
    }

    private static void CheckEnergy(double expected, double actual)
    {
        if (!double.IsFinite(actual) || Math.Abs(actual - expected) > expected * 1e-11)
            throw new RetryOnCpu("FFT energy check failed.");
    }

    public void Fourier(Complex[,] data, CancellationToken token)
    {
        int n = data.GetLength(0);
        using var a = new Buffer<ComplexPair>(_device, data.Length);
        using var b = new Buffer<ComplexPair>(_device, data.Length);
        using var twiddles = new Buffer<ComplexPair>(_device, n);
        double energy = Prepare(data, n, a, twiddles, token);
        Transform(n, n, n, 0, a.Handle, b.Handle, twiddles.Handle, token);
        Transform(n, n, n, 0, b.Handle, a.Handle, twiddles.Handle, token);

        // Never publish a partial transform. CPU fallback must see the original array.
        var cells = MemoryMarshal.CreateSpan(ref data[0, 0], data.Length);
        var values = a.Values;
        var result = ArrayPool<Complex>.Shared.Rent(data.Length);
        try
        {
            double transformedEnergy = 0;
            for (int i = 0; i < cells.Length; i++)
            {
                double re = values[i].Real.Value, im = values[i].Imaginary.Value;
                transformedEnergy += re * re + im * im;
                result[i] = new(re, im);
            }
            CheckEnergy(energy, transformedEnergy / cells.Length);
            token.ThrowIfCancellationRequested();
            result.AsSpan(0, cells.Length).CopyTo(cells);
        }
        finally { ArrayPool<Complex>.Shared.Return(result); }
    }

    // Keep only the illuminated pupil rows between passes. The second pass
    // inserts the missing zero rows, shifts the origin and returns power.
    public double[,] Psf(Complex[,] pupil, int n, double normalization)
    {
        var token = ComputationCancellation.Current;
        int width = pupil.GetLength(0);
        using var a = new Buffer<ComplexPair>(_device, pupil.Length);
        using var b = new Buffer<ComplexPair>(_device, width * n);
        using var power = new Buffer<Pair>(_device, n * n);
        using var roots = new Buffer<ComplexPair>(_device, n);
        double energy = Prepare(pupil, n, a, roots, token);
        // Separate serial encoders keep the intermediate buffer dependency
        // on the device. There is no CPU consumer between the two passes.
        token.ThrowIfCancellationRequested();
        using var pool = new Pool();
        var command = StartCommand(_queue);
        int stages = BitOperations.Log2((uint)n), threads = Math.Min(256, n / 2);
        Encode(command, _fft, new(n, stages, width, Components: 1), width, threads, n * 16,
            a.Handle, b.Handle, roots.Handle);
        Encode(command, _fft, new(n, stages, width, Components: 2), n, threads, n * 16,
            b.Handle, power.Handle, roots.Handle);
        token.ThrowIfCancellationRequested();
        Complete(command);
        PsfObserver.Value?.Invoke(PsfStep.Readback);
        var psf = new double[n, n];
        ReadImage(power.Values, psf, normalization, energy, token);
        PsfObserver.Value?.Invoke(PsfStep.Verified);
        return psf;
    }

    private static void ReadImage(ReadOnlySpan<Pair> values, double[,] psf, double normalization,
        double energy, CancellationToken token)
    {
        int n = psf.GetLength(0);
        double total = 0;
        for (int y = 0; y < n; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < n; x++)
            {
                double v = values[y * n + x].Value;
                if (v < 0) throw new RetryOnCpu("Invalid PSF power.");
                total += v;
                psf[y, x] = v / normalization * 100;
            }
        }
        CheckEnergy(energy, total / (n * n));
    }

    // MTF needs line powers only. Preserve the CPU summation order and
    // use the shared scalar correlation, complex DC and frequency scaling.
    public (Complex[], Complex[]) PupilPower(Complex[,] pupil, int n)
    {
        var token = ComputationCancellation.Current;
        int width = pupil.GetLength(0);
        using var input = new Buffer<ComplexPair>(_device, pupil.Length);
        using var powers = new Buffer<Pair>(_device, 2 * width * n);
        using var roots = new Buffer<ComplexPair>(_device, n);
        double energy = Prepare(pupil, n, input, roots, token);
        Transform(n, 2 * width, width, 3, input.Handle, powers.Handle, roots.Handle, token);
        var axes = ReadAxes(powers.Values, width, n, energy, token);
        PsfObserver.Value?.Invoke(PsfStep.AxesVerified);
        return axes;
    }

    private static (Complex[] Tangential, Complex[] Sagittal) ReadAxes(ReadOnlySpan<Pair> values,
        int width, int n, double energy, CancellationToken token)
    {
        Complex[] Axis(ReadOnlySpan<Pair> lines)
        {
            var sum = new Complex[n];
            for (int row = 0; row < width; row++)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < n; i++)
                    sum[i] += lines[row * n + i].Value;
            }
            CheckEnergy(energy, sum.Sum(z => z.Real) / n);
            return sum;
        }
        return (Axis(values), Axis(values[(width * n)..]));
    }
}
