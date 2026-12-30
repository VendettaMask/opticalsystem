// Ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

// Scalar effective epsilon from fields::get_eps on the simulation grid.
// The E-tensor query does not include a D-conductivity term in Meep 1.25.
public sealed record NanoDielectricSlice(IReadOnlyList<Complex> Permittivity, bool UsesLorentzPoles)
{
    public Complex IndexAt(int pixel) => Complex.Sqrt(Permittivity[pixel]);
}

internal sealed partial class NanoFdtd
{
    // Store the material ID selected during ADE setup on each E edge.
    // No structure reclassification, geometric fill or field phase here.
    private sealed class DielectricMonitor
    {
        private readonly byte[][]? _ids;
        private readonly Complex[]? _poleInverse;
        private readonly double[][]? _inverse;
        internal bool UsesLorentzPoles => _ids != null;

        // monitor.cpp::get_chi1inv_at_pt. With no susceptibility on the
        // fixed-frequency E tensor, its two matrix inversions cancel. Use
        // the solver's actual diagonal, including any subpixel averaging.
        internal DielectricMonitor(double[][] inverse) => _inverse = inverse;

        internal DielectricMonitor(int length, double wavelength)
        {
            _ids = [new byte[length], new byte[length], new byte[length]];
            _poleInverse = new Complex[Fits.Length + 1];
            _poleInverse[0] = Complex.One;
            double f = 1000 / wavelength;
            for (int j = 0; j < Fits.Length; j++)
            {
                // susceptibility.cpp::lorentzian_susceptibility::chi1.
                // These media have isotropic, diagonal Lorentz poles.
                Complex eps = Complex.One;
                foreach (var pole in Fits[j])
                {
                    double f0 = 1000 / pole.Resonance;
                    double gamma = f0 * pole.Damping;
                    eps += pole.Strength * f0 * f0 / new Complex(f0 * f0 - f * f, -gamma * f);
                }
                _poleInverse[j + 1] = Complex.One / eps;
            }
        }

        internal void Assign(int axis, int first, int count, NanoMaterial material) =>
            _ids![axis].AsSpan(first, count).Fill((byte)(1 + (int)material));

        // monitor.cpp::fields::get_eps, fields::get_chi1inv. Average
        // inverse diagonal entries *after* interpolation of each staggered
        // component. Periodic material values carry no Bloch phase.
        internal Complex At(Grid grid, double x, double y, double z, int parity, Func<int, int, int, int> index)
        {
            Complex trace = default;
            for (int axis = 0; axis < 3; axis++)
            {
                var taps = ProbeStencil(grid, (NanoFieldComponent)axis, x, y, z, default, 1, parity, index, material: true);
                Complex entry = default;
                foreach (var tap in taps)
                    entry += tap.Weight.Real * (_inverse != null ? _inverse[axis][tap.Index] : _poleInverse![_ids![axis][tap.Index]]);
                trace += entry;
            }
            var eps = 3 / trace;
            if (!Complex.IsFinite(eps)) throw new ArithmeticException("场监视器出现非有限值，请检查网格和材料。");
            return eps;
        }
    }
}
