using System.Numerics;
using System.Runtime.CompilerServices;

namespace OpticalSystemDesign.MicroOptics;

// Dense complex systems of a single Fourier truncation. Row-major storage,
// no external BLAS dependency or nested thread pools in the wavelength loop.
internal sealed partial class RcwaMatrix(int size)
{
    private readonly Complex[] _a = new Complex[checked(size * size)];
    internal int Size => size;

    internal Complex this[int row, int col]
    {
        get => _a[row * size + col];
        set => _a[row * size + col] = value;
    }

    internal static RcwaMatrix Identity(int n)
    {
        var a = new RcwaMatrix(n);
        for (int i = 0; i < n; i++) a[i, i] = 1;
        return a;
    }

    public static RcwaMatrix operator +(RcwaMatrix a, RcwaMatrix b) => a.Combine(1, b);
    public static RcwaMatrix operator -(RcwaMatrix a, RcwaMatrix b) => a.Combine(-1, b);

    internal RcwaMatrix Combine(Complex factor, RcwaMatrix b)
    {
        var result = new RcwaMatrix(size);
        for (int i = 0; i < _a.Length; i++) result._a[i] = _a[i] + factor * b._a[i];
        return result;
    }

    internal RcwaMatrix Scale(Complex factor)
    {
        var result = new RcwaMatrix(size);
        for (int i = 0; i < _a.Length; i++) result._a[i] = _a[i] * factor;
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static RcwaMatrix operator *(RcwaMatrix a, RcwaMatrix b)
    {
        int n = a.Size;
        var result = new RcwaMatrix(n);
        var c = result._a;
        for (int i = 0; i < n * n; i += n)
            for (int k = 0; k < n; k++)
            {
                var v = a._a[i + k];
                if (v == Complex.Zero) continue;
                int offset = k * n;
                for (int j = 0; j < n; j++) c[i + j] += v * b._a[offset + j];
            }
        return result;
    }

    // Partial pivoting, one elimination for all right hand sides.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal RcwaMatrix Solve(RcwaMatrix right)
    {
        int n = size;
        var lu = (Complex[])_a.Clone();
        var result = new RcwaMatrix(n);
        var b = result._a;
        right._a.CopyTo(b, 0);
        for (int k = 0; k < n; k++)
        {
            int pivot = k;
            double best = 0;
            for (int i = k; i < n; i++)
            {
                var v = lu[i * n + k];
                double magnitude = v.Real * v.Real + v.Imaginary * v.Imaginary;
                if (magnitude > best) { best = magnitude; pivot = i; }
            }
            if (best < 1e-28 || !double.IsFinite(best))
                throw new ArithmeticException("RCWA 矩阵接近奇异，请检查周期和傅里叶阶数。");
            if (pivot != k)
            {
                for (int j = 0; j < n; j++)
                {
                    int a1 = pivot * n + j, a2 = k * n + j;
                    (lu[a1], lu[a2]) = (lu[a2], lu[a1]);
                    (b[a1], b[a2]) = (b[a2], b[a1]);
                }
            }
            int row = k * n;
            var inv = Complex.One / lu[row + k];
            for (int j = k + 1; j < n; j++) lu[row + j] *= inv;
            for (int j = 0; j < n; j++) b[row + j] *= inv;
            for (int i = row + n; i < n * n; i += n)
            {
                var factor = lu[i + k];
                if (factor == Complex.Zero) continue;
                for (int j = k + 1; j < n; j++) lu[i + j] -= factor * lu[row + j];
                for (int j = 0; j < n; j++) b[i + j] -= factor * b[row + j];
            }
        }
        for (int k = n - 1; k > 0; k--)
            for (int i = 0; i < k * n; i += n)
            {
                var v = lu[i + k];
                if (v == Complex.Zero) continue;
                for (int j = 0; j < n; j++) b[i + j] -= v * b[k * n + j];
            }
        return result;
    }
}
