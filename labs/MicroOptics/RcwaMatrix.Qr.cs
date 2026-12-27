// C# port of S4/RNP (7fd00a231610bff51f5c7de5f723e3956eab7453), 2026-12-27.
// Copyright (c) 1992-2010 The University of Tennessee. All rights reserved.
// See third_party/S4/RNP-LICENSE.txt and S4-NOTICE.txt.
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using static System.Numerics.Complex;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class RcwaMatrix
{
    // S4/RNP/Eigensystems.cpp zlahqr_(wantt=true, wantz=true).
    // The subdiagonal starts real after HessenbergReductionUnblocked.
    private void Lahqr(int lo, int hi, RcwaMatrix z, CancellationToken token)
    {
        double small = MinNormal * ((hi - lo + 1) / Ulp);
        Span<Complex> tail = stackalloc Complex[1];
        for (int i = hi; i > lo; i--)
        {
            int l = lo;
            bool converged = false;
            for (int its = 0; its < 30; its++)
            {
                token.ThrowIfCancellationRequested();
                int k;
                for (k = i; k > l; k--)
                {
                    var sub = this[k, k - 1];
                    if (Abs1(sub) <= small) break;
                    double test = Abs1(this[k - 1, k - 1]) + Abs1(this[k, k]);
                    if (test == 0)
                    {
                        if (k - 2 >= lo) test += Math.Abs(this[k - 1, k - 2].Real);
                        if (k + 1 <= hi) test += Math.Abs(this[k + 1, k].Real);
                    }
                    if (Math.Abs(sub.Real) > Ulp * test) continue;
                    double ab = Math.Max(Abs1(sub), Abs1(this[k - 1, k]));
                    double ba = Math.Min(Abs1(sub), Abs1(this[k - 1, k]));
                    double gap = Abs1(this[k - 1, k - 1] - this[k, k]);
                    double aa = Math.Max(Abs1(this[k, k]), gap);
                    double bb = Math.Min(Abs1(this[k, k]), gap);
                    double s = aa + ab;
                    if (ba * (ab / s) <= Math.Max(small, Ulp * (bb * (aa / s)))) break;
                }
                l = k;
                if (l > lo) this[l, l - 1] = Zero;
                if (l >= i) { converged = true; break; }

                var t = this[i, i];
                if (its == 10) t = this[l, l] + .75 * Math.Abs(this[l + 1, l].Real);
                else if (its == 20) t += .75 * Math.Abs(this[i, i - 1].Real);
                else
                {
                    var u = Sqrt(this[i - 1, i]) * Sqrt(this[i, i - 1]);
                    double s = Abs1(u);
                    if (s != 0)
                    {
                        var x = .5 * (this[i - 1, i - 1] - t);
                        double sx = Abs1(x);
                        s = Math.Max(s, sx);
                        var y = s * Sqrt((x / s) * (x / s) + (u / s) * (u / s));
                        if (sx > 0 && x.Real / sx * y.Real + x.Imaginary / sx * y.Imaginary < 0) y = -y;
                        t -= u * (u / (x + y));
                    }
                }

                Complex alpha;
                int m;
                for (m = i - 1; ; m--)
                {
                    var h11 = this[m, m];
                    var h11s = h11 - t;
                    double h21 = this[m + 1, m].Real;
                    double s = Abs1(h11s) + Math.Abs(h21);
                    alpha = h11s / s;
                    tail[0] = h21 / s;
                    if (m == l || Math.Abs(this[m, m - 1].Real) * Math.Abs(tail[0].Real)
                        <= Ulp * (Abs1(alpha) * (Abs1(h11) + Abs1(this[m + 1, m + 1])))) break;
                }
                for (k = m; k < i; k++)
                {
                    if (k > m)
                    {
                        alpha = this[k, k - 1];
                        tail[0] = this[k + 1, k - 1];
                    }
                    var t1 = Reflector(ref alpha, tail);
                    if (k > m)
                    {
                        this[k, k - 1] = alpha;
                        this[k + 1, k - 1] = Zero;
                    }
                    var v2 = tail[0];
                    double t2 = (t1 * v2).Real;
                    var ct1 = Conjugate(t1);
                    for (int j = k * size + k; j < _a.Length; j += size)
                    {
                        var sum = ct1 * _a[j] + t2 * _a[j + 1];
                        _a[j] -= sum;
                        _a[j + 1] -= sum * v2;
                    }
                    ApplyPair(k, 0, Math.Min(k + 2, i), t1, t2, Conjugate(v2));
                    z.ApplyPair(k, lo, hi, t1, t2, Conjugate(v2));
                    if (k == m && m > l)
                    {
                        Complex temp = One - t1;
                        temp /= temp.Magnitude;
                        this[m + 1, m] *= Conjugate(temp);
                        if (m + 2 <= i) this[m + 2, m + 1] *= temp;
                        for (int j = m; j <= i; j++)
                            if (j != m + 1) Phase(j, temp);
                    }
                }
                var last = this[i, i - 1];
                if (last.Imaginary != 0)
                {
                    this[i, i - 1] = last.Magnitude;
                    Phase(i, Conjugate(last / last.Magnitude));
                }
            }
            if (!converged) throw ModeFailure();
        }

        void Phase(int j, Complex factor)
        {
            for (int p = j + 1; p < Size; p++) this[j, p] *= factor;
            ScaleVector(_a.AsSpan(j * Size, j), Conjugate(factor));
            ScaleVector(z._a.AsSpan(j * Size + lo, hi - lo + 1), Conjugate(factor));
        }
    }

    private void ApplyPair(int k, int first, int last, Complex t1, double t2, Complex cv2)
    {
        int length = last - first + 1;
        var a = _a.AsSpan(k * size + first, length);
        var b = _a.AsSpan((k + 1) * size + first, length);
        // S4/RNP/Eigensystems.cpp:1260-1273, two independent rows of
        // H or Z at once. Keep both complex products uncontracted.
        int i = 0;
        if (Avx.IsSupported && length >= 4)
        {
            var x = MemoryMarshal.Cast<Complex, Vector256<double>>(a);
            var y = MemoryMarshal.Cast<Complex, Vector256<double>>(b);
            var tr = Vector256.Create(t1.Real);
            var ti = Vector256.Create(t1.Imaginary);
            var t = Vector256.Create(t2);
            var vr = Vector256.Create(cv2.Real);
            var vi = Vector256.Create(cv2.Imaginary);
            for (int j = 0; j < x.Length; j++)
            {
                var u = x[j];
                var v = y[j];
                var sum = Avx.AddSubtract(tr * u, ti * Avx.Permute(u, 5)) + t * v;
                x[j] = u - sum;
                y[j] = v - Avx.AddSubtract(vr * sum, vi * Avx.Permute(sum, 5));
            }
            i = 2 * x.Length;
        }
        for (; i < length; i++)
        {
            Complex sum = t1 * a[i] + t2 * b[i];
            a[i] -= sum;
            b[i] -= sum * cv2;
        }
    }
}
