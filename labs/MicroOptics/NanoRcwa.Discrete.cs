// Copyright (C) 2009-2011, Stanford University. Written by Victor Liu.
// SPDX-License-Identifier: GPL-2.0-or-later
// C# port 2026-12-27 from S4 7fd00a231610bff51f5c7de5f723e3956eab7453.
// See third_party/S4 for the notice, source map and license.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoRcwa
{
    private readonly record struct Tensor(Complex A, Complex B, Complex C, Complex D)
    {
        // S4/fmm/fmm_kottke.cpp sym2x2rot.
        public Tensor Rotate(double x, double y)
        {
            var a = x * A + y * B;
            var b = x * B - y * A;
            var c = x * C + y * D;
            var d = x * D - y * C;
            return new(x * a + y * c, x * b + y * d, x * c - y * a, x * d - y * b);
        }
    }

    private static Tensor Kottke(Complex first, Complex second, double fill, double x, double y)
    {
        var a = new Tensor(first, 0, 0, first).Rotate(x, y);
        var b = new Tensor(second, 0, 0, second).Rotate(x, y);
        var aa = fill * (-1 / a.A) + (1 - fill) * (-1 / b.A);
        var ab = fill * (a.B / a.A) + (1 - fill) * (b.B / b.A);
        var ac = fill * (a.C / a.A) + (1 - fill) * (b.C / b.A);
        var ad = fill * (a.D - a.B * a.C / a.A) + (1 - fill) * (b.D - b.B * b.C / b.A);
        return new Tensor(-1 / aa, -ab / aa, -ac / aa, ad - ab * ac / aa).Rotate(x, -y);
    }

    // FMMGetEpsilon_FFT and FMMGetEpsilon_Kottke. Scalar material inputs,
    // including mixed pixels with more than one foreground material.
    private (RcwaMatrix Inv, RcwaMatrix Epsilon2, RcwaMatrix XX) Discretize(Layer layer,
        Complex host, Complex[] materials, CancellationToken token)
    {
        bool smooth = _options.Form == NanoS4Form.Subpixel;
        var (u, v) = Grid(false);
        double lx = (_cell.UniformX ? _cell.Y : _cell.X) / 1000;
        double ly = Ridge ? 0 : _cell.Y / 1000;
        var shapes = layer.Regions.Select(r => r.Geometry).Select(s => Ridge
            ? s with { X = _cell.UniformX ? s.Y : s.X, Y = 0, Width = _cell.UniformX ? s.Length : s.Width, Length = 0 }
            : s).ToArray();
        var eps = new Complex[shapes.Length + 1];
        eps[0] = host;
        for (int i = 0; i < shapes.Length; i++) eps[i + 1] = materials[(int)shapes[i].Material];
        var fill = new double[eps.Length];
        var zz = new Complex[u * v];
        var xx = smooth ? new Complex[u * v] : zz;
        var xy = smooth ? new Complex[u * v] : null;
        var yx = smooth ? new Complex[u * v] : null;
        var yy = smooth ? new Complex[u * v] : zz;
        for (int i = 0; i < u; i++)
        {
            token.ThrowIfCancellationRequested();
            for (int j = 0; j < v; j++)
            {
                double x = lx * ((double)i / u - .5), y = ly * ((double)j / v - .5);
                int k = Shift(j, v) + Shift(i, u) * v;
                fill[0] = 1;
                for (int a = 0; a < shapes.Length; a++)
                {
                    double fraction = NanoS4Flow.Fraction(shapes[a], x, y, lx / u, ly / v, Ridge);
                    fill[a + 1] = fraction > 0 ? fraction : 0;
                    fill[0] -= fill[a + 1];
                }
                int count = 0, first = -1, second = -1;
                for (int a = 0; a < fill.Length; a++)
                    if (Math.Abs(fill[a]) > 2 * RcwaMatrix.Eps)
                    {
                        if (count == 0) first = a;
                        if (count == 1) second = a;
                        count++;
                    }
                if (count == 1)
                {
                    xx[k] = yy[k] = zz[k] = eps[first];
                    continue;
                }
                if (smooth && count == 2)
                {
                    if (second > first) (first, second) = (second, first);
                    var normal = NanoS4Flow.Normal(shapes[first - 1], lx * ((i + .5) / u - .5), ly * ((j + .5) / v - .5));
                    if (normal != (0, 0))
                    {
                        zz[k] = fill[first] * eps[first] + fill[second] * eps[second];
                        var tensor = Kottke(eps[first], eps[second], fill[first], normal.X, normal.Y);
                        xx[k] = tensor.A;
                        xy![k] = tensor.B;
                        yx![k] = tensor.C;
                        yy[k] = tensor.D;
                        continue;
                    }
                }
                Complex avg = 0;
                for (int a = 0; a < fill.Length; a++)
                    if (fill[a] != 0) avg += fill[a] * eps[a];
                xx[k] = yy[k] = zz[k] = avg;
            }
        }

        int n = _waves.Length;
        RcwaMatrix Block(Complex[] values) => FourierBlock(values, u, v, _options.Lanczos, token);
        var z = Block(zz);
        var inverse = z.Solve(RcwaMatrix.Identity(n), token);
        var e2 = new RcwaMatrix(2 * n);
        var ex = smooth ? Block(xx) : z;
        int a0 = _cell.UniformX ? n : 0, a1 = n - a0;
        e2.SetBlock(a0, a0, ex);
        e2.SetBlock(a1, a1, smooth ? Block(yy) : z);
        if (smooth)
        {
            e2.SetBlock(a0, a1, Block(xy!));
            e2.SetBlock(a1, a0, Block(yx!));
        }
        return (inverse, e2, ex);
    }
}
