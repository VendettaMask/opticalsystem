// Copyright (C) 2009-2011, Stanford University. Written by Victor Liu.
// SPDX-License-Identifier: GPL-2.0-or-later
// C# port 2026-12-27 from S4 7fd00a231610bff51f5c7de5f723e3956eab7453.
// See third_party/S4 for the notice, source map and license.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoRcwa
{
    // fmm_common.cpp GetLanczosSmoothingOrder / GetLanczosSmoothingFactor.
    // The second reciprocal vector is zero on a 1D lattice.
    private double LanczosFactor(int m, int n)
    {
        double x = _cell.X / 1000, y = _cell.Y / 1000;
        double gx = y * (1 / (x * y)), gy = x * (1 / (x * y));
        if (_cell.UniformX) { gx = 0; gy = y * (1 / (y * y)); }
        if (_cell.UniformY) { gx = x * (1 / (x * x)); gy = 0; }
        var last = _waves[^1];
        double mp1 = (double.Hypot(last.X, last.Y) + Math.Min(gx, gy)) * _options.Width;
        return Math.Pow(Jinc(double.Hypot(m * gx, n * gy) / (2 * mp1 + 1)), _options.Power);
    }

    private bool Ridge => _cell.UniformX != _cell.UniformY;

    // fmm_FFT, Kottke, PolBasisVL, PolBasisNV and PolBasisJones use
    // slightly different rules for the invariant axis of a grating.
    private (int U, int V) Grid(bool field)
    {
        bool singleton = field ? !(_options.Normal || _options.Jones) : _options.Form != NanoS4Form.Subpixel;
        int Size(int extent) => singleton && extent == 0 ? 1 : NextFastSize(Math.Max(1, extent) * _options.Resolution);
        return _cell.UniformX ? (Size(_extent.N), Size(_extent.M)) : (Size(_extent.M), Size(_extent.N));
    }

    private void CheckGrid()
    {
        // pattern_discretize_cell integrates the supplied shapes inside
        // one centered cell. It does not wrap a clipped fragment across
        // the boundary. An invariant direction has no sampled edge.
        if (_options.Discrete && _cell.Objects.Any(s =>
                (!_cell.UniformX && 2 * Math.Abs(s.X) + s.SizeX > _cell.X) ||
                (!_cell.UniformY && 2 * Math.Abs(s.Y) + s.SizeY > _cell.Y)))
            throw new InvalidDataException("S4 离散分解要求结构不跨越以首个结构为中心的周期边界。");
        foreach (bool field in new[] { false, true })
        {
            if (field ? !_options.Polarized : !_options.Discrete) continue;
            var (u, v) = Grid(field);
            // The source reads index 2*order directly and shifts by half
            // a grid. Reject aliased or partially uninitialized layouts.
            if (u <= 2 * (_cell.UniformX ? _extent.N : _extent.M) ||
                v <= 2 * (_cell.UniformX ? _extent.M : _extent.N) || (u > 1 && u % 2 != 0) ||
                (v > 1 && v % 2 != 0) || (long)u * v > 1_048_576)
                throw new InvalidDataException("S4 网格需覆盖所有频差并能半格移位，请调整分辨率或阶数。");
        }
    }

    private static int Shift(int i, int n) => i >= n / 2 ? i - n / 2 : i + n / 2;

    private RcwaMatrix FourierBlock(Complex[] input, int u, int v, bool lanczos, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var ft = new NanoS4Fft(u).Transform(input, v);
        int n = _waves.Length;
        var block = new RcwaMatrix(n);
        double ing2 = 1d / (u * v);
        for (int j = 0; j < n; j++)
        {
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < n; i++)
            {
                int a = _waves[i].M - _waves[j].M, b = _waves[i].N - _waves[j].N;
                if (_cell.UniformX) (a, b) = (b, a);
                if (a < 0) a += u;
                if (b < 0) b += v;
                // fmm_FFT applies Lanczos after wrapping the two indices.
                double sigma = !lanczos ? 1 : _cell.UniformX ? LanczosFactor(b, a) : LanczosFactor(a, b);
                block[i, j] = ing2 * sigma * ft[b + a * v];
            }
        }
        return block;
    }

    // fmm_PolBasisJones.cpp vfield_to_Jones_vector.
    private static (Complex X, Complex Y) JonesVector(double tx, double ty)
    {
        double norm = double.Hypot(tx, ty), theta, eta;
        if (norm < RcwaMatrix.Eps)
        {
            theta = 0;
            eta = .25 * Math.PI;
        }
        else
        {
            theta = Math.Atan2(ty, tx);
            eta = .125 * Math.PI * (1 + Math.Cos(Math.PI * Math.Min(norm, 1)));
        }
        double ce = Math.Cos(eta), se = Math.Sin(eta), ct = Math.Cos(theta), st = Math.Sin(theta);
        var phase = new Complex(ct, st);
        return (phase * new Complex(ct * ce, -st * se), phase * new Complex(st * ce, ct * se));
    }

    private sealed record Projection(RcwaMatrix? XX, RcwaMatrix? XY, RcwaMatrix? YY, RcwaMatrix.Lu? Jones);

    // FMMGetEpsilon_PolBasisVL, FMMGetEpsilon_PolBasisNV and
    // FMMGetEpsilon_PolBasisJones. The field belongs to one patterned layer.
    private Projection MakeBasis(Layer layer, CancellationToken token)
    {
        var (u, v) = Grid(true);
        double[] vec;
        if (Ridge)
        {
            vec = new double[2 * u * v];
            for (int k = 1; k < vec.Length; k += 2) vec[k] = 1;
        }
        else
        {
            vec = NanoS4Flow.Generate(_cell.X / 1000, _cell.Y / 1000,
                layer.Regions.Select(r => r.Geometry).ToArray(), u, v, token);
            double max = 0;
            for (int i = 0; i < vec.Length; i += 2)
                max = Math.Max(max, double.Hypot(vec[i], vec[i + 1]));
            if (!_options.Normal && !(max > 0))
                throw new ArithmeticException("S4 矢量场为零，请提高分辨率或阶数。");
            for (int i = 0; i < vec.Length; i += 2)
            {
                if (!_options.Normal) { vec[i] *= 1 / max; vec[i + 1] *= 1 / max; continue; }
                double len = double.Hypot(vec[i], vec[i + 1]);
                if (len > 0) { vec[i] /= len; vec[i + 1] /= len; }
                else { vec[i] = 1; vec[i + 1] = 0; }
            }
        }
        var x = new Complex[u * v];
        var y = new Complex[u * v];
        for (int j = 0; j < v; j++)
            for (int i = 0; i < u; i++)
            {
                int src = 2 * (i + j * u), k = Shift(j, v) + Shift(i, u) * v;
                if (_options.Jones) (x[k], y[k]) = JonesVector(vec[src], vec[src + 1]);
                else { x[k] = vec[src]; y[k] = vec[src + 1]; }
            }
        var input = new Complex[u * v];
        RcwaMatrix Block(Func<Complex, Complex, Complex> op)
        {
            for (int i = 0; i < input.Length; i++) input[i] = op(x[i], y[i]);
            return FourierBlock(input, u, v, false, token);
        }
        if (!_options.Jones)
            return new(Block((a, _) => a * a), Block((a, b) => a * b), Block((_, b) => b * b), null);

        int n = _waves.Length;
        var p = new RcwaMatrix(2 * n);
        p.SetBlock(0, 0, Block((_, b) => b));
        p.SetBlock(n, 0, Block((a, _) => -a));
        p.SetBlock(0, n, Block((a, _) => Complex.Conjugate(a)));
        p.SetBlock(n, n, Block((_, b) => Complex.Conjugate(b)));
        return new(null, null, null, p.Factor(token));
    }

    private RcwaMatrix ApplyBasis(Layer layer, RcwaMatrix epsilon, RcwaMatrix eta, CancellationToken token)
    {
        Projection field;
        lock (layer) field = layer.CachedBasis ??= MakeBasis(layer, token);
        int n = epsilon.Size;
        var result = new RcwaMatrix(2 * n);
        var inverse = eta.Solve(RcwaMatrix.Identity(n), token);
        if (field.Jones != null)
        {
            result.SetBlock(0, 0, epsilon);
            result.SetBlock(n, n, inverse);
            field.Jones.ApplyJones(result, token);
        }
        else
        {
            var delta = inverse - epsilon;
            var xx = epsilon + delta.Multiply(field.XX!, token);
            var off = delta.Multiply(field.XY!, token);
            var yy = epsilon + delta.Multiply(field.YY!, token);
            result.SetBlock(0, 0, xx);
            result.SetBlock(0, n, off);
            result.SetBlock(n, 0, off);
            result.SetBlock(n, n, yy);
        }
        if (_cell.UniformX)
        {
            // The 1D S4 lattice lies along x. Swap the two magnetic axes.
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    (result[i, j], result[n + i, n + j]) = (result[n + i, n + j], result[i, j]);
                    (result[n + i, j], result[i, n + j]) = (result[i, n + j], result[n + i, j]);
                }
        }
        return result;
    }
}
