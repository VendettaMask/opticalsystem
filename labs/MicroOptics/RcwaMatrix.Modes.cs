// C# port of S4/RNP (7fd00a231610bff51f5c7de5f723e3956eab7453), 2026-12-27.
// Copyright (c) 1992-2010 The University of Tennessee. All rights reserved.
// See third_party/S4/RNP-LICENSE.txt and S4-NOTICE.txt.
using System.Numerics;
using static System.Numerics.Complex;

namespace OpticalSystemDesign.MicroOptics;

// RNP/Eigensystems.cpp: Eigensystem, right eigenvectors, complex double.
// The managed backend uses RNP's unblocked Hessenberg and ZLAHQR routines.
internal sealed partial class RcwaMatrix
{
    internal const double Eps = 2.2204460492503131e-16;
    private const double MinNormal = 2.2250738585072014e-308;
    private const double Ulp = 2 * Eps;
    private const double SafeMin = MinNormal / Ulp;

    internal (Complex[] Values, RcwaMatrix Vectors) Modes(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var h = Copy();
        var z = Identity(size);
        double small = Math.Sqrt(MinNormal) / Ulp;
        double norm = _a.Max(v => v.Magnitude);
        if (!double.IsFinite(norm)) throw ModeFailure();
        double target = norm > 0 ? Math.Clamp(norm, small, 1 / small) : 0;
        if (norm != target)
            for (int i = 0; i < h._a.Length; i++) h._a[i] *= target / norm;

        var scale = new double[size];
        var (lo, hi) = h.Balance(scale, token);
        h.Hessenberg(lo, hi, z, token);
        h.Lahqr(lo, hi, z, token);
        var values = new Complex[size];
        for (int i = 0; i < size; i++) values[i] = h[i, i];
        h.Trevc(values, z, token);
        z.BackBalance(lo, hi, scale);
        for (int j = 0; j < size; j++)
        {
            var col = z._a.AsSpan(j * size, size);
            ScaleVector(col, 1 / Norm2(col));
            int k = 0;
            double max = 0;
            for (int i = 0; i < size; i++)
            {
                double v = col[i].Real * col[i].Real + col[i].Imaginary * col[i].Imaginary;
                if (v > max) { max = v; k = i; }
            }
            if (!(max > 0) || !double.IsFinite(Abs1(values[j]))) throw ModeFailure();
            ScaleVector(col, Conjugate(col[k]) / Math.Sqrt(max));
            col[k] = col[k].Real;
            if (norm != target) values[j] *= norm / target;
        }
        return (values, z);
    }

    private static ArithmeticException ModeFailure() =>
        new("RCWA 层本征模未收敛，请检查材料和傅里叶阶数。");

    private static void ScaleVector(Span<Complex> v, Complex s)
    {
        for (int i = 0; i < v.Length; i++) v[i] *= s;
    }

    // TBLAS::Norm2
    private static double Norm2(ReadOnlySpan<Complex> v)
    {
        double ssq = 1, scale = 0;
        foreach (var x in v)
        {
            Accumulate(Math.Abs(x.Real));
            Accumulate(Math.Abs(x.Imaginary));
        }
        return scale * Math.Sqrt(ssq);
        void Accumulate(double t)
        {
            if (t == 0) return;
            if (scale < t)
            {
                double r = scale / t;
                ssq = ssq * r * r + 1;
                scale = t;
            }
            else
            {
                double r = t / scale;
                ssq += r * r;
            }
        }
    }

    // zgebal_('B'). Indices and permutation entries are zero-based.
    private (int Lo, int Hi) Balance(double[] scale, CancellationToken token)
    {
        int k = 0, l = size - 1;
        void Exchange(int j, int dest)
        {
            scale[dest] = j;
            if (j == dest) return;
            for (int i = 0; i <= l; i++)
                (this[i, j], this[i, dest]) = (this[i, dest], this[i, j]);
            for (int i = k; i < Size; i++)
                (this[j, i], this[dest, i]) = (this[dest, i], this[j, i]);
        }
        for (int j = l; j >= 0 && l > 0; j--)
        {
            int i = 0;
            while (i <= l && (i == j || this[j, i] == Zero)) i++;
            if (i <= l) continue;
            Exchange(j, l);
            j = l--;
        }
        for (int j = k; j <= l && k < l; j++)
        {
            int i = k;
            while (i <= l && (i == j || this[i, j] == Zero)) i++;
            if (i <= l) continue;
            Exchange(j, k);
            j = k++;
        }
        for (int i = k; i <= l; i++) scale[i] = 1;
        const double min2 = SafeMin * 2, max2 = 1 / min2;
        bool changed;
        do
        {
            token.ThrowIfCancellationRequested();
            changed = false;
            for (int i = k; i <= l; i++)
            {
                double c = 0, r = 0;
                for (int j = k; j <= l; j++)
                    if (j != i) { c += Abs1(this[j, i]); r += Abs1(this[i, j]); }
                if (c == 0 || r == 0) continue;
                double ca = this[MaximumIndex(_a.AsSpan(i * size, l + 1)), i].Magnitude;
                int ir = k;
                for (int j = k + 1; j < size; j++)
                    if (Abs1(this[i, j]) > Abs1(this[i, ir])) ir = j;
                double ra = this[i, ir].Magnitude;
                double g = r / 2, f = 1, s = c + r;
                if (!double.IsFinite(s)) throw ModeFailure();
                while (c < g && Math.Max(Math.Max(f, c), ca) < max2 && Math.Min(Math.Min(r, g), ra) > min2)
                {
                    f *= 2; c *= 2; ca *= 2; r /= 2; g /= 2; ra /= 2;
                }
                g = c / 2;
                while (g >= r && Math.Max(r, ra) < max2 && Math.Min(Math.Min(f, c), Math.Min(g, ca)) > min2)
                {
                    f /= 2; c /= 2; g /= 2; ca /= 2; r *= 2; ra *= 2;
                }
                if (c + r >= .95 * s || (f < 1 && scale[i] < 1 && f * scale[i] <= SafeMin)
                    || (f > 1 && scale[i] > 1 && scale[i] >= (1 / SafeMin) / f)) continue;
                scale[i] *= f;
                changed = true;
                for (int j = k; j < size; j++) this[i, j] *= 1 / f;
                for (int j = 0; j <= l; j++) this[j, i] *= f;
            }
        } while (changed);
        return (k, l);
    }

    // zgebak_('B','R')
    private void BackBalance(int lo, int hi, double[] scale)
    {
        if (lo != hi)
            for (int i = lo; i <= hi; i++) ScaleRow(i, scale[i]);
        for (int ii = 0; ii < size; ii++)
        {
            if (ii >= lo && ii <= hi) continue;
            int i = ii < lo ? lo - 1 - ii : ii;
            int k = (int)scale[i];
            if (i != k)
                for (int j = 0; j < size; j++) (this[i, j], this[k, j]) = (this[k, j], this[i, j]);
        }
    }

    // TLASupport.h: Pythag3 and GenerateElementaryReflector.
    private static double Beta(Complex alpha, double norm)
    {
        double w = Math.Max(Math.Max(Math.Abs(alpha.Real), Math.Abs(alpha.Imaginary)), norm);
        if (w == 0) return 0;
        double x = alpha.Real / w, y = alpha.Imaginary / w, z = norm / w;
        return (alpha.Real > 0 ? -w : w) * Math.Sqrt(x * x + y * y + z * z);
    }

    private static Complex Reflector(ref Complex alpha, Span<Complex> tail)
    {
        double norm = Norm2(tail);
        if (norm == 0 && alpha.Imaginary == 0) return Zero;
        double beta = Beta(alpha, norm);
        int count = 0;
        while (Math.Abs(beta) < SafeMin)
        {
            count++;
            ScaleVector(tail, 1 / SafeMin);
            alpha *= 1 / SafeMin;
            beta *= 1 / SafeMin;
        }
        if (count > 0) beta = Beta(alpha, Norm2(tail));
        Complex tau = (beta - alpha) / beta;
        ScaleVector(tail, One / (alpha - beta));
        while (count-- > 0) beta *= SafeMin;
        alpha = beta;
        return tau;
    }

    // HessenbergReductionUnblocked. Keep reflectors below the first
    // subdiagonal until zunghr_ has formed the unitary matrix.
    private void Hessenberg(int lo, int hi, RcwaMatrix z, CancellationToken token)
    {
        var tau = new Complex[size];
        var work = new Complex[hi + 1];
        for (int i = lo; i < hi; i++)
        {
            token.ThrowIfCancellationRequested();
            int first = i + 1;
            var v = _a.AsSpan(i * size + first, hi - i);
            var alpha = v[0];
            tau[i] = Reflector(ref alpha, v[1..]);
            v[0] = One;
            if (tau[i] != Zero)
            {
                // ApplyElementaryReflector<'R'>
                Array.Clear(work);
                for (int k = 0; k < v.Length; k++)
                    Axpy(_a.AsSpan((k + first) * size, work.Length), work, v[k]);
                for (int k = 0; k < v.Length; k++)
                    Axpy(work, _a.AsSpan((k + first) * size, work.Length), -tau[i] * Conjugate(v[k]));
                ApplyLeft(first, first, size - 1, v, Conjugate(tau[i]));
            }
            v[0] = alpha;
        }
        // zunghr_ / GenerateOrthognalMatrixFromElementaryReflectors.
        for (int i = hi - 1; i >= lo; i--)
        {
            token.ThrowIfCancellationRequested();
            int first = i + 1;
            var v = _a.AsSpan(i * size + first, hi - i);
            var alpha = v[0];
            v[0] = One;
            z.ApplyLeft(first, first + 1, hi, v, tau[i]);
            for (int k = 1; k < v.Length; k++) z[first + k, first] = -tau[i] * v[k];
            z[first, first] = One - tau[i];
            v[0] = alpha;
            v[1..].Clear();
        }
    }

    private void ApplyLeft(int row, int start, int end, ReadOnlySpan<Complex> v, Complex tau)
    {
        if (tau == Zero) return;
        for (int j = start; j <= end; j++)
        {
            var col = _a.AsSpan(j * size + row, v.Length);
            Complex dot = 0;
            for (int i = 0; i < v.Length; i++) dot += Conjugate(col[i]) * v[i];
            Axpy(v, col, -tau * Conjugate(dot));
        }
    }

    // ztrevc_('B'), right vectors only. Solve and backtransform from the
    // last column to the first so the remaining Schur vectors are intact.
    private void Trevc(Complex[] values, RcwaMatrix z, CancellationToken token)
    {
        var work = new Complex[size];
        var cnorm = new double[size];
        for (int j = 1; j < size; j++)
            for (int i = 0; i < j; i++) cnorm[j] += Abs1(this[i, j]);
        for (int ki = size - 1; ki >= 0; ki--)
        {
            token.ThrowIfCancellationRequested();
            double smin = Math.Max(Ulp * Abs1(values[ki]), MinNormal * (size / Ulp));
            for (int k = 0; k < ki; k++)
            {
                work[k] = -this[k, ki];
                var diag = values[k] - values[ki];
                this[k, k] = Abs1(diag) < smin ? smin : diag;
            }
            var column = z._a.AsSpan(ki * size, size);
            if (ki > 0)
            {
                var rhs = work.AsSpan(0, ki);
                double scale = SolveTrVScaled(rhs, cnorm.AsSpan(0, ki));
                ScaleVector(column, scale);
                z.MultiplyAdd(rhs, column);
            }
            ScaleVector(column, 1 / Abs1(column[MaximumIndex(column)]));
            for (int k = 0; k < ki; k++) this[k, k] = values[k];
        }
    }

    // RNP::SolveTrV_Scaled<'U','N','N','Y'>. Eigensystem already
    // rescales the input below 1/sqrt(DBL_MIN)*ulp, so tscal = 1.
    private double SolveTrVScaled(Span<Complex> x, ReadOnlySpan<double> cnorm)
    {
        const double big = 1 / SafeMin;
        double xmax = 0;
        foreach (var v in x) xmax = Math.Max(xmax, Math.Abs(v.Real / 2) + Math.Abs(v.Imaginary / 2));
        double grow = .5 / Math.Max(xmax, SafeMin), bound = grow;
        for (int j = x.Length - 1; j >= 0; j--)
        {
            if (grow <= SafeMin) { bound = 0; break; }
            double tjj = Abs1(this[j, j]);
            bound = tjj >= SafeMin ? Math.Min(bound, Math.Min(1, tjj) * grow) : 0;
            grow = tjj + cnorm[j] >= SafeMin ? grow * (tjj / (tjj + cnorm[j])) : 0;
        }
        if (bound > SafeMin)
        {
            for (int j = x.Length - 1; j >= 0; j--)
            {
                if (x[j] == Zero) continue;
                x[j] /= this[j, j];
                Axpy(_a.AsSpan(j * size, j), x[..j], -x[j]);
            }
            return 1;
        }

        double scale = 1;
        if (xmax > big * .5)
        {
            scale = (big * .5) / xmax;
            ScaleVector(x, scale);
            xmax = big;
        }
        else xmax *= 2;
        for (int j = x.Length - 1; j >= 0; j--)
        {
            double xj = Abs1(x[j]), tjj = Abs1(this[j, j]);
            if (tjj == 0)
            {
                x.Clear();
                x[j] = One;
                scale = xmax = 0;
            }
            else
            {
                if (tjj < 1 && xj > tjj * big)
                {
                    double rec = tjj > SafeMin ? 1 / xj : tjj * big / xj / Math.Max(1, cnorm[j]);
                    ScaleVector(x, rec);
                    scale *= rec;
                    xmax *= rec;
                }
                x[j] /= this[j, j];
            }
            xj = Abs1(x[j]);
            if (xj > 1 ? cnorm[j] > (big - xmax) / xj : xj * cnorm[j] > big - xmax)
            {
                double rec = .5 / Math.Max(1, xj);
                ScaleVector(x, rec);
                scale *= rec;
            }
            if (j > 0)
            {
                Axpy(_a.AsSpan(j * size, j), x[..j], -x[j]);
                xmax = Abs1(x[MaximumIndex(x[..j])]);
            }
        }
        return scale;
    }
}
