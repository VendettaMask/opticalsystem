// Copyright (C) 2009-2011, Stanford University. Written by Victor Liu.
// SPDX-License-Identifier: GPL-2.0-or-later
// C# port 2026-12-27 from S4 7fd00a231610bff51f5c7de5f723e3956eab7453.
// See third_party/S4 for the notice, source map and license.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoRcwa
{
    // S4.cpp Simulation_ComputeLayerModes. kp*phi is used on both sides
    // of the layer. In a homogeneous scalar layer S4 uses phi == NULL.
    private sealed record LayerModes(double Thickness, Complex[] Q, RcwaMatrix KpPhi, RcwaMatrix? Phi);

    // S4/fmm/fmm_closed.cpp FMMGetEpsilon_ClosedForm, scalar media.
    private (RcwaMatrix Inv, RcwaMatrix Epsilon2) EpsilonMatrices(Layer layer, Complex host,
        Complex[] materials, CancellationToken token)
    {
        int n = _waves.Length;
        var eye = RcwaMatrix.Identity(n);
        var epsilon = eye.Scale(host);
        bool ridge = _cell.UniformX != _cell.UniformY;
        bool experimental = _options.Form == NanoS4Form.Experimental;
        var eta = ridge || _options.Polarized || experimental ? eye.Scale(1 / host) : null;
        foreach (var region in layer.Regions)
        {
            Complex value = materials[(int)region.Material];
            epsilon = epsilon.Combine(value - host, region.Shape);
            if (eta != null) eta = eta.Combine(1 / value - 1 / host, region.Shape);
        }
        // S4.cpp Simulation_ComputeLayerModes. The discrete branch uses
        // inverse(FFT(eps)) for the z block, including polarized variants.
        if (_options.Discrete)
        {
            var grid = Discretize(layer, host, materials, token);
            if (!_options.Polarized) return (grid.Inv, grid.Epsilon2);
            return (grid.Inv, ApplyBasis(layer, grid.XX, eta!, token));
        }
        if (_options.Polarized) return (eta!, ApplyBasis(layer, epsilon, eta!, token));
        // fmm_experimental.cpp FMMGetEpsilon_Experimental, scalar materials.
        var epsilon2 = new RcwaMatrix(2 * n);
        if (experimental)
        {
            epsilon2.SetBlock(0, 0, epsilon);
            epsilon2.SetBlock(n, n, epsilon);
            return (eta!, epsilon2);
        }
        var inv = epsilon.Solve(eye, token);
        // S4's 1D lattice is along X. Exchange the two diagonal blocks
        // when the editor's periodic direction is Y.
        var lower = ridge ? eta!.Solve(eye, token) : epsilon;
        epsilon2.SetBlock(0, 0, _cell.UniformX ? lower : epsilon);
        epsilon2.SetBlock(n, n, _cell.UniformX ? epsilon : lower);
        return (inv, epsilon2);
    }

    // S4/rcwa.cpp MakeKPMatrix. Real frequency, magnetic (Hx, Hy) basis.
    private static RcwaMatrix MakeKPMatrix(double omega, double[] kx, double[] ky,
        RcwaMatrix? inverse, Complex eta)
    {
        int n = kx.Length;
        var kp = new RcwaMatrix(2 * n);
        double w2 = omega * omega;
        if (inverse == null)
        {
            for (int i = 0; i < n; i++)
            {
                kp[i, i] = w2 - ky[i] * eta * ky[i];
                kp[n + i, i] = kx[i] * eta * ky[i];
                kp[i, n + i] = ky[i] * eta * kx[i];
                kp[n + i, n + i] = w2 - kx[i] * eta * kx[i];
            }
            return kp;
        }
        kp.SetBlock(0, 0, inverse);
        kp.SetBlock(n, 0, inverse);
        kp.SetBlock(0, n, inverse);
        kp.SetBlock(n, n, inverse);
        for (int i = 0; i < n; i++)
        {
            kp.ScaleColumn(i, -ky[i]);
            kp.ScaleColumn(i + n, kx[i]);
        }
        for (int i = 0; i < n; i++)
        {
            kp.ScaleRow(i, ky[i]);
            kp.ScaleRow(i + n, -kx[i]);
        }
        for (int i = 0; i < 2 * n; i++) kp[i, i] += w2;
        return kp;
    }

    // SolveLayerEigensystem_uniform, omega.imag() == 0.
    private static LayerModes Uniform(double thickness, Complex eps, double omega, double[] kx, double[] ky)
    {
        int n = kx.Length;
        var kp = MakeKPMatrix(omega, kx, ky, null, 1 / eps);
        var q = new Complex[2 * n];
        for (int i = 0; i < n; i++)
        {
            Complex v = eps * (omega * omega) - kx[i] * kx[i] - ky[i] * ky[i];
            if (Math.Abs(v.Imaginary) <= 4 * RcwaMatrix.Eps * Math.Abs(v.Real))
                q[i] = v.Real >= 0 ? Math.Sqrt(v.Real) : new Complex(0, Math.Sqrt(-v.Real));
            else
            {
                q[i] = Complex.Sqrt(v);
                if (q[i].Imaginary < 0) q[i] = -q[i];
            }
            q[i + n] = q[i];
        }
        return new(thickness, q, kp, null);
    }

    // SolveLayerEigensystem, S4 portable complex path. No real or
    // symmetric reduction. phi contains the right eigenvectors.
    private LayerModes ComputeLayerModes(Layer layer, double thickness, double omega, double[] kx, double[] ky,
        Complex[] materials, CancellationToken token)
    {
        int n = kx.Length;
        Complex eps = layer.Host is { } m ? materials[(int)m] : Complex.One;
        if (layer.Regions.Length == 0) return Uniform(thickness, eps, omega, kx, ky);
        var (inv, epsilon2) = EpsilonMatrices(layer, eps, materials, token);
        var kp = MakeKPMatrix(omega, kx, ky, inv, default);
        var op = epsilon2.Multiply(kp, token);
        for (int i = 0; i < n; i++)
        {
            op[i, i] -= kx[i] * kx[i];
            op[i + n, i] -= ky[i] * kx[i];
            op[i, i + n] -= kx[i] * ky[i];
            op[i + n, i + n] -= ky[i] * ky[i];
        }
        var (q, phi) = op.Modes(token);
        for (int i = 0; i < 2 * n; i++)
        {
            q[i] = Complex.Sqrt(q[i]);
            if (q[i].Imaginary < 0) q[i] = -q[i];
        }
        return new(thickness, q, kp.Multiply(phi, token), phi);
    }
}
