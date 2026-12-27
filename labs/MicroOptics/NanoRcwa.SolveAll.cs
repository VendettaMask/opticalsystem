// Copyright (C) 2009-2011, Stanford University. Written by Victor Liu.
// SPDX-License-Identifier: GPL-2.0-or-later
// C# port 2026-12-27 from S4 7fd00a231610bff51f5c7de5f723e3956eab7453.
// See third_party/S4 for the notice, source map and license.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoRcwa
{
    // S4/rcwa.cpp SolveAll. Store the four quadrants of each interface
    // separately instead of addressing them by leading dimension n4.
    private sealed record Interface(RcwaMatrix Sba, RcwaMatrix Saa, RcwaMatrix Sbb, RcwaMatrix Sab);

    private static Interface MakeInterface(LayerModes p, LayerModes q, CancellationToken token)
    {
        int n2 = p.Q.Length;
        var in1 = p.KpPhi.Solve(q.KpPhi, token);
        for (int i = 0; i < n2; i++) in1.ScaleRow(i, p.Q[i]);
        double maxel = q.Q.Max(v => v.Magnitude);
        for (int i = 0; i < n2; i++)
            in1.ScaleColumn(i, q.Q[i].Magnitude < RcwaMatrix.Eps * maxel ? 0 : 1 / q.Q[i]);

        var in2 = q.Phi ?? RcwaMatrix.Identity(n2);
        if (p.Phi != null) in2 = p.Phi.Solve(in2, token);
        var t1 = in2;
        in2 = (in2 - in1).Scale(.5);
        in1 = (in1 + t1).Scale(.5);

        // Invert via RNP::LinearSolve on the identity, using the same LU
        // factors and pivots as the zgetrf / zgetri pair in SolveAll.
        var saa = in1.Solve(RcwaMatrix.Identity(n2), token);
        var sba = in2.Multiply(saa, token);
        var sab = saa.Multiply(in2, token).Scale(-1);
        var sbb = in1 + in2.Multiply(sab, token);
        for (int j = 0; j < n2; j++)
        {
            var sp = Complex.Exp(p.Q[j] * new Complex(0, p.Thickness));
            var sq = Complex.Exp(q.Q[j] * new Complex(0, q.Thickness));
            sba.ScaleColumn(j, sp);
            saa.ScaleColumn(j, sp);
            sbb.ScaleColumn(j, sq);
            sab.ScaleColumn(j, sq);
        }
        return new(sba, saa, sbb, sab);
    }

    // The upstream block factorization is independent of the excitation.
    // Reuse it for the two air-side RHS. The backward incident wave is zero.
    private static Complex[][] SolveAll(LayerModes[] layers, Complex[][] incident, CancellationToken token)
    {
        int nlayers = layers.Length, n2 = layers[0].Q.Length;
        var row = new Interface[nlayers];
        var p = new RcwaMatrix.Lu[nlayers];
        var q = new RcwaMatrix[nlayers];
        for (int j = 1; j < nlayers; j++)
        {
            token.ThrowIfCancellationRequested();
            row[j] = MakeInterface(layers[j - 1], layers[j], token);
        }
        // P[1] is identity and Q[1] is zero.
        for (int i = 2; i < nlayers; i++)
        {
            var t1 = row[i - 1].Sab.Scale(-1);
            if (i > 2)
            {
                var rhs = p[i - 1].Solve(row[i - 1].Sbb, token);
                t1 += q[i - 1].Multiply(rhs, token);
            }
            q[i] = row[i].Saa.Multiply(t1, token);
            var block = row[i].Sba.Multiply(t1, token);
            for (int j = 0; j < n2; j++) block[j, j] += 1;
            p[i] = block.Factor(token);
        }

        Complex[] SolveRhs(Complex[] a0)
        {
            // ab = [a0, b0, a1, b1, ..., aN, bN].
            var ab = new Complex[2 * nlayers * n2];
            Span<Complex> A(int j) => ab.AsSpan(2 * j * n2, n2);
            Span<Complex> B(int j) => ab.AsSpan((2 * j + 1) * n2, n2);
            a0.CopyTo(A(0));
            row[1].Sba.MultiplyAdd(a0, B(0));
            row[1].Saa.MultiplyAdd(a0, A(1));
            var t1 = new Complex[n2];
            var t2 = new Complex[n2];
            for (int j = 1; j + 1 < nlayers; j++)
            {
                token.ThrowIfCancellationRequested();
                var next = row[j + 1];
                next.Sba.MultiplyAdd(A(j), B(j));
                next.Saa.MultiplyAdd(A(j), A(j + 1));
                if (j == 1) continue;
                B(j - 1).CopyTo(t1);
                p[j].Solve(t1);
                Array.Clear(t2);
                q[j].MultiplyAdd(t1, t2, -1);
                next.Sba.MultiplyAdd(t2, B(j));
                next.Saa.MultiplyAdd(t2, A(j + 1));
            }
            for (int j = 2; j < nlayers; j++)
            {
                p[j].Solve(B(j - 1));
                q[j].MultiplyAdd(B(j - 1), A(j), -1);
            }
            for (int j = nlayers - 2; j > 0; j--)
            {
                Array.Clear(t1);
                row[j].Sbb.MultiplyAdd(B(j), t1);
                if (j > 1) p[j].Solve(t1);
                var b = B(j - 1);
                for (int i = 0; i < n2; i++) b[i] += t1[i];
                if (j > 1) q[j].MultiplyAdd(t1, A(j), -1);
                row[j].Sab.MultiplyAdd(B(j), A(j));
            }
            return ab;
        }
        return [SolveRhs(incident[0]), SolveRhs(incident[1])];
    }

    // S4/rcwa.cpp GetZPoyntingFluxComponents at the two zero-thickness
    // uniform air ports. phi is the identity and TranslateAmplitudes is a no-op.
    private static (double[] Forward, double[] Backward) GetZPoyntingFluxComponents(
        LayerModes air, double omega, ReadOnlySpan<Complex> ab)
    {
        int n2 = air.Q.Length, n = n2 / 2;
        var a3 = new Complex[n2];
        var b3 = new Complex[n2];
        for (int i = 0; i < n2; i++)
        {
            a3[i] = ab[i] / (omega * air.Q[i]);
            b3[i] = ab[n2 + i] / (omega * air.Q[i]);
        }
        var a2 = air.KpPhi.Multiply(a3);
        var b2 = air.KpPhi.Multiply(b3);
        var forward = new double[n];
        var backward = new double[n];
        for (int i = 0; i < n; i++)
            for (int k = i; k < n2; k += n)
            {
                var diff = .5 * (Complex.Conjugate(ab[n2 + k]) * a2[k] - Complex.Conjugate(b2[k]) * ab[k]);
                forward[i] += (Complex.Conjugate(a2[k]) * ab[k]).Real + diff.Real;
                backward[i] += -(Complex.Conjugate(b2[k]) * ab[n2 + k]).Real + diff.Real;
            }
        return (forward, backward);
    }
}
