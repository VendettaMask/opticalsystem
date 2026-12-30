// Ported from NanoComp/meep v1.25.0, Copyright (C) 2005-2022 MIT.
// SPDX-License-Identifier: GPL-2.0-or-later
// See third_party/meep/README.md for file and function correspondence.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Pair = System.Runtime.Intrinsics.Vector128<double>;
using Quad = System.Runtime.Intrinsics.Vector256<double>;

namespace OpticalSystemDesign.MicroOptics;

// structure_chunk::use_pml, pml_x. The unit cell is periodic in X and Y,
// with air at both Z boundaries. Only Z has sigma and kappa.
// Lengths (including c*dt) have the same units throughout this calculation.
internal readonly record struct NanoMeepPml(double Sigma, double SigmaW, double Kappa = 1, double KappaW = 1)
{
    internal bool Active => Sigma != 0 || SigmaW != 0 || Kappa > 1 || KappaW > 1;

    internal static NanoMeepPml[] Layers(int nz, int depth, double dz, double dt, bool magnetic,
        NanoPmlOptions? options = null, bool lower = true, bool upper = true)
    {
        const double integral = 1.0 / 3, integralU = 1.0 / 4;
        double thickness = options?.ThicknessNm ?? depth * dz;
        double prefactor = -Math.Log(options?.AsymptoticReflection ?? 1e-15) / (4 * thickness * integral);
        double stretch = ((options?.MeanStretch ?? 1) - 1) / integralU;
        int halfCells = (int)(thickness * (2 / dz) + .5);
        (double Sigma, double Kappa) At(int halfIndex)
        {
            int distance = Math.Min(lower ? halfIndex : int.MaxValue, upper ? 2 * (nz - 1) - halfIndex : int.MaxValue);
            double x = .5 * dz * (halfCells - distance);
            if (x <= 0) return (0, 1);
            double u = x / thickness;
            double profile = u * u;
            return (.5 * dt * prefactor * profile, 1 + stretch * profile * u);
        }
        var layers = new NanoMeepPml[nz];
        for (int k = 0; k < nz - 1; k++)
        {
            var vertex = At(2 * k);
            var edge = At(2 * k + 1);
            var (s, w) = magnetic ? (edge, vertex) : (vertex, edge);
            layers[k] = new(s.Sigma, w.Sigma, s.Kappa, w.Kappa);
        }
        return layers;
    }

    // step_db chooses dsigu=Z for X, dsig=Z for Y. The longitudinal D/B
    // update is unstretched. In air it is also W in step_update_EDHB.
    // Keep fu and fw separate so the same kernel can update real fields
    // or one / two complex Yee sites in parallel.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Update(ref double x, ref double y, ref double z, ref double fu, ref double fw, double du, double dv, double dw)
    {
        double inverse = 1 / (Kappa + Sigma);
        double previousU = fu;
        fu += du;
        x = (x * (Kappa - Sigma) + fu - previousU) * inverse;
        y = (y * (Kappa - Sigma) + dv) * inverse;
        double previousW = fw;
        fw += dw;
        z += fw * (KappaW + SigmaW) - previousW * (KappaW - SigmaW);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Update(ref Quad x, ref Quad y, ref Quad z, ref Quad fu, ref Quad fw, Quad du, Quad dv, Quad dw)
    {
        double inverse = 1 / (Kappa + Sigma);
        Quad previousU = fu;
        fu += du;
        x = (x * (Kappa - Sigma) + fu - previousU) * inverse;
        y = (y * (Kappa - Sigma) + dv) * inverse;
        Quad previousW = fw;
        fw += dw;
        z += fw * (KappaW + SigmaW) - previousW * (KappaW - SigmaW);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Update(ref Pair x, ref Pair y, ref Pair z, ref Pair fu, ref Pair fw, Pair du, Pair dv, Pair dw)
    {
        double inverse = 1 / (Kappa + Sigma);
        Pair previousU = fu;
        fu += du;
        x = (x * (Kappa - Sigma) + fu - previousU) * inverse;
        y = (y * (Kappa - Sigma) + dv) * inverse;
        Pair previousW = fw;
        fw += dw;
        z += fw * (KappaW + SigmaW) - previousW * (KappaW - SigmaW);
    }
}

// gaussian_src_time::dipole, src_time::current and fields_chunk::step_source.
// Non-integrated electric source, as selected by Scheme and Python by default.
// Use micrometres here, including for the upstream float cutoff comparison.
internal readonly struct NanoMeepGaussian
{
    private readonly double _omega, _width, _peak, _cutoff, _end, _ramp;
    private readonly NanoCurrentSamples? _samples;
    // Scheme continuous-src: start-time = 0, cutoff = 3, finite end-time.
    internal NanoMeepGaussian(double omegaPerNm, double widthNm, NanoSourceProfile? profile)
        : this(omegaPerNm, widthNm)
    {
        _samples = profile?.Current;
        if (profile?.EndFs is double end)
        {
            _end = (float)(end * .299792458);
            _ramp = profile.RampFs * .299792458;
        }
    }
    internal NanoMeepGaussian(double omegaPerNm, double widthNm, double cutoff = 6)
    {
        _omega = 1000 * omegaPerNm;
        _width = widthNm / 1000;
        _peak = _width * cutoff;
        double end = _peak;
        while (Math.Exp(-end * end / (2 * _width * _width)) < 1e-100) end *= .9;
        _cutoff = (float)end;
    }

    // meep.hpp gaussian_src_time::last_time and Scheme run-sources+.
    // The comparison uses fields::round_time on the simulation clock,
    // but the requested duration after the source is a double.
    internal double LastTime => _samples?.End ?? (_end > 0 ? _end : (float)(_peak + _cutoff));
    internal Complex Current(double time, double dt) =>
        _samples?.Current(time, dt) ?? (Dipole(time+dt)-Dipole(time))/dt;

    internal static int StepsUntil(double dtNm, double endTime)
    {
        double dt = dtNm / 1000;
        int step = checked((int)Math.Ceiling(endTime / dt));
        while (step > 0 && (float)((step - 1) * dt) >= endTime) step--;
        while ((float)(step * dt) < endTime) step++;
        return step;
    }

    internal Complex Dipole(double time)
    {
        // Meep src/sources.cpp::continuous_src_time::dipole.
        if (_end > 0)
        {
            if ((float)time < 0 || (float)time > _end) return Complex.Zero;
            var cw = Complex.FromPolarCoordinates(1, -_omega * time) * (Complex.One / new Complex(0, -_omega));
            if (_ramp == 0) return cw;
            return cw * (1 + Math.Tanh(time / _ramp - 3)) * (1 + Math.Tanh((_end - time) / _ramp - 3)) * .25;
        }
        double t = time - _peak;
        if ((float)Math.Abs(t) > _cutoff) return Complex.Zero;
        var amplitude = Complex.One / new Complex(0, -_omega);
        return Math.Exp(-t * t / (2 * _width * _width)) * Complex.FromPolarCoordinates(1, -_omega * t) * amplitude;
    }

    // sources.cpp::add_volume_source: one factor of resolution for
    // each zero-size direction. step.cpp samples at t for B and t+dt/2 for D.
    internal double PointIncrement(int step, double dtNm, double spacingNm, bool magnetic = false, int emptyAxes = 3)
    {
        double dt = dtNm / 1000, t = step * dt + (magnetic ? 0 : .5 * dt);
        double current = Current(t, dt).Real;
        double a = 1000 / spacingNm;
        double scale = emptyAxes switch { 0 => 1, 1 => a, 2 => a * a, _ => a * a * a };
        return -scale * current * dt;
    }

    internal Complex SheetIncrement(int step, double dtNm, double dzNm)
    {
        double dt = dtNm / 1000, t = step * dt + .5 * dt;
        var current = (Dipole(t + dt) - Dipole(t)) / dt;
        return -(1000 / dzNm) * current * dt;
    }
}
