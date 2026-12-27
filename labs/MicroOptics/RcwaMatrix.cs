// C# port of S4/RNP (7fd00a231610bff51f5c7de5f723e3956eab7453), 2026-12-27.
// Copyright (c) 1992-2010 The University of Tennessee. All rights reserved.
// See third_party/S4/RNP-LICENSE.txt and S4-NOTICE.txt.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace OpticalSystemDesign.MicroOptics;

// S4/RNP/TBLAS.h, LinearSolve.h. Column-major as in the original BLAS calls.
internal sealed partial class RcwaMatrix(int size)
{
    private readonly Complex[] _a = new Complex[checked(size * size)];
    internal int Size => size;

    internal Complex this[int row, int col]
    {
        get => _a[row + col * size];
        set => _a[row + col * size] = value;
    }

    internal static RcwaMatrix Identity(int n)
    {
        var a = new RcwaMatrix(n);
        for (int i = 0; i < n; i++) a[i, i] = 1;
        return a;
    }

    private RcwaMatrix Copy()
    {
        var copy = new RcwaMatrix(size);
        _a.CopyTo(copy._a, 0);
        return copy;
    }

    internal void ScaleColumn(int col, Complex scale)
    {
        for (int i = col * size, end = i + size; i < end; i++) _a[i] *= scale;
    }

    internal void ScaleRow(int row, Complex scale)
    {
        for (int i = row; i < _a.Length; i += size) _a[i] *= scale;
    }

    internal void SetBlock(int row, int col, RcwaMatrix block)
    {
        for (int j = 0; j < block.Size; j++)
            Array.Copy(block._a, j * block.Size, _a, row + (col + j) * size, block.Size);
    }

    public static RcwaMatrix operator +(RcwaMatrix a, RcwaMatrix b) => a.Combine(1, b);
    public static RcwaMatrix operator -(RcwaMatrix a, RcwaMatrix b) => a.Combine(-1, b);

    internal RcwaMatrix Combine(Complex factor, RcwaMatrix b)
    {
        var result = Copy();
        Axpy(b._a, result._a, factor);
        return result;
    }

    internal RcwaMatrix Scale(Complex factor)
    {
        var result = new RcwaMatrix(size);
        for (int i = 0; i < _a.Length; i++) result._a[i] = _a[i] * factor;
        return result;
    }

    // Unit-stride TBLAS::Axpy. The vector path performs two independent
    // complex operations in exactly the scalar multiply/add order.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Axpy(ReadOnlySpan<Complex> x, Span<Complex> y, Complex alpha)
    {
        int i = 0;
        if (Avx.IsSupported && x.Length >= 4)
        {
            var a = Vector256.Create(alpha.Real);
            var b = Vector256.Create(alpha.Imaginary);
            var src = MemoryMarshal.Cast<Complex, Vector256<double>>(x);
            var dst = MemoryMarshal.Cast<Complex, Vector256<double>>(y);
            for (int k = 0; k < src.Length; k++)
            {
                var v = src[k];
                dst[k] += Avx.AddSubtract(a * v, b * Avx.Permute(v, 5));
            }
            i = 2 * src.Length;
        }
        for (; i < x.Length; i++) y[i] += alpha * x[i];
    }

    private static double Abs1(Complex z) => Math.Abs(z.Real) + Math.Abs(z.Imaginary);

    private static int MaximumIndex(ReadOnlySpan<Complex> x)
    {
        int best = 0;
        double mv = Abs1(x[0]);
        for (int i = 1; i < x.Length; i++)
        {
            double cv = Abs1(x[i]);
            if (cv > mv) { best = i; mv = cv; }
        }
        return best;
    }

    // Wavelength sweeps already run concurrently. Only split RHS columns
    // for the large bases of a local solve.
    private void Columns(CancellationToken token, Action<int> column)
    {
        if (size >= 512)
            Parallel.For(0, size, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token }, column);
        else
            for (int j = 0; j < size; j++)
            {
                token.ThrowIfCancellationRequested();
                column(j);
            }
    }

    public static RcwaMatrix operator *(RcwaMatrix a, RcwaMatrix b) => a.Multiply(b);

    // The j (RHS) columns in MultMM and left SolveTrM are independent.
    // Schedule a group per worker so that adjacent RHS use the same A
    // column while it is in cache. Never change the order of k for a RHS.
    private void ColumnGroups(CancellationToken token, Action<int, int> group)
    {
        const int width = 8;
        Parallel.For(0, (size + width - 1) / width,
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token },
            g => group(g * width, Math.Min((g + 1) * width, size)));
    }

    // MultMM<'N','N'> and MultMV<'N'>.
    internal RcwaMatrix Multiply(RcwaMatrix b, CancellationToken token = default)
    {
        var c = new RcwaMatrix(size);
        if (size < 512)
            Columns(token, j => MultiplyAdd(b._a.AsSpan(j * size, size), c._a.AsSpan(j * size, size)));
        else ColumnGroups(token, (start, end) =>
        {
            // S4/RNP/TBLAS.h:937-945. alpha=1, beta=0.
            for (int k = 0; k < size; k++)
            {
                var col = _a.AsSpan(k * size, size);
                for (int j = start; j < end; j++)
                    if (b[k, j] != Complex.Zero)
                        Axpy(col, c._a.AsSpan(j * size, size), b[k, j]);
            }
        });
        return c;
    }

    internal void MultiplyAdd(ReadOnlySpan<Complex> x, Span<Complex> y, double alpha = 1)
    {
        for (int k = 0; k < x.Length; k++)
            if (x[k] != Complex.Zero)
                Axpy(_a.AsSpan(k * size, size), y, alpha * x[k]);
    }

    internal Complex[] Multiply(Complex[] x)
    {
        var y = new Complex[size];
        MultiplyAdd(x, y);
        return y;
    }

    internal RcwaMatrix Solve(RcwaMatrix right, CancellationToken token = default) =>
        Factor(token).Solve(right, token);

    // RNP::LinearSolve<'N'>. Keep the row swaps for the subsequent
    // LUSolve calls on the same block P in rcwa.cpp::SolveAll.
    internal Lu Factor(CancellationToken token)
    {
        var lu = Copy();
        var pivots = new int[size];
        for (int j = 0; j < size; j++)
        {
            token.ThrowIfCancellationRequested();
            var col = lu._a.AsSpan(j * size, size);
            int jp = pivots[j] = j + MaximumIndex(col[j..]);
            if (col[jp] == Complex.Zero || !double.IsFinite(Abs1(col[jp])))
                throw new ArithmeticException("RCWA 矩阵接近奇异，请检查周期和傅里叶阶数。");
            if (jp != j)
                for (int k = 0; k < size; k++)
                    (lu[j, k], lu[jp, k]) = (lu[jp, k], lu[j, k]);
            var inv = Complex.One / col[j];
            for (int i = j + 1; i < size; i++) col[i] *= inv;
            // TBLAS::Rank1Update
            for (int k = j + 1; k < size; k++)
                if (lu[j, k] != Complex.Zero)
                    Axpy(col[(j + 1)..], lu._a.AsSpan(k * size + j + 1, size - j - 1), -lu[j, k]);
        }
        return new(lu, pivots);
    }

    internal sealed class Lu(RcwaMatrix lu, int[] pivots)
    {
        // fmm_PolBasisJones.cpp: MultTrM, SolveTrM, then the two
        // TLASupport::ApplyPermutations passes in their source order.
        internal void ApplyJones(RcwaMatrix b, CancellationToken token)
        {
            int n = lu.Size;
            foreach (bool upper in new[] { true, false })
            {
                lu.Columns(token, j =>
                {
                    var col = b._a.AsSpan(j * n, n);
                    for (int step = 0; step < n; step++)
                    {
                        int k = upper ? step : n - 1 - step;
                        var temp = col[k];
                        if (temp == Complex.Zero) continue;
                        if (upper)
                        {
                            Axpy(lu._a.AsSpan(k * n, k), col[..k], temp);
                            col[k] *= lu[k, k];
                        }
                        else Axpy(lu._a.AsSpan(k * n + k + 1, n - k - 1), col[(k + 1)..], temp);
                    }
                });
                for (int step = 0; step < n; step++)
                {
                    token.ThrowIfCancellationRequested();
                    int j = upper ? step : n - 1 - step;
                    var col = b._a.AsSpan(j * n, n);
                    for (int k = upper ? 0 : j + 1; k < (upper ? j : n); k++)
                        if (lu[k, j] != Complex.Zero)
                            Axpy(b._a.AsSpan(k * n, n), col, -lu[k, j]);
                    if (upper) ScaleVector(col, 1 / lu[j, j]);
                }
            }
            for (int i = 0; i < n; i++)
                if (i != pivots[i])
                    for (int j = 0; j < n; j++)
                        (b[i, j], b[pivots[i], j]) = (b[pivots[i], j], b[i, j]);
            for (int j = n - 1; j >= 0; j--)
                if (j != pivots[j])
                    for (int i = 0; i < n; i++)
                        (b[i, j], b[i, pivots[j]]) = (b[i, pivots[j]], b[i, j]);
        }

        internal RcwaMatrix Solve(RcwaMatrix rhs, CancellationToken token)
        {
            var b = rhs.Copy();
            int n = lu.Size;
            if (n < 512)
                lu.Columns(token, j => Solve(b._a.AsSpan(j * n, n)));
            else lu.ColumnGroups(token, (start, end) =>
            {
                // S4/RNP/LinearSolve.h row swaps, then the two left solves
                // from TBLAS.h:1434-1469, no transpose, alpha=1.
                for (int j = start; j < end; j++)
                    for (int k = 0; k < n; k++)
                        if (pivots[k] != k)
                            (b[k, j], b[pivots[k], j]) = (b[pivots[k], j], b[k, j]);
                for (int k = 0; k < n; k++)
                {
                    var lower = lu._a.AsSpan(k * n + k + 1, n - k - 1);
                    for (int j = start; j < end; j++)
                        if (b[k, j] != Complex.Zero)
                            Axpy(lower, b._a.AsSpan(j * n + k + 1, n - k - 1), -b[k, j]);
                }
                for (int k = n - 1; k >= 0; k--)
                {
                    var upper = lu._a.AsSpan(k * n, k);
                    for (int j = start; j < end; j++)
                    {
                        if (b[k, j] == Complex.Zero) continue;
                        b[k, j] /= lu[k, k];
                        Axpy(upper, b._a.AsSpan(j * n, k), -b[k, j]);
                    }
                }
            });
            return b;
        }

        // SolveTrM<'L','L','N','U'> then SolveTrM<'L','U','N','N'>.
        internal void Solve(Span<Complex> b)
        {
            int n = lu.Size;
            for (int j = 0; j < n; j++)
                if (pivots[j] != j) (b[j], b[pivots[j]]) = (b[pivots[j]], b[j]);
            for (int j = 0; j < n; j++)
                if (b[j] != Complex.Zero)
                    Axpy(lu._a.AsSpan(j * n + j + 1, n - j - 1), b[(j + 1)..], -b[j]);
            for (int j = n - 1; j >= 0; j--)
            {
                if (b[j] == Complex.Zero) continue;
                b[j] /= lu[j, j];
                Axpy(lu._a.AsSpan(j * n, j), b[..j], -b[j]);
            }
        }
    }
}
