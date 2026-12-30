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
            : this([new byte[length], new byte[length], new byte[length]], wavelength) { }

        private NanoMeepMedium?[]? _media;
        private byte[]? _vertices;
        private int _plane;
        private double _frequency;

        private double[][]? _weights;
        private double[][]? _averaged;
        internal void SetMedia(NanoMeepMedium?[] media, byte[] vertices, int plane, double[][]? weights, double[][]? averaged) =>
            (_media, _vertices, _plane, _weights, _averaged) = (media, vertices, plane, weights, averaged);

        internal DielectricMonitor AtWavelength(double wavelength)
        {
            if (_ids == null) return this;
            var copy = new DielectricMonitor(_ids, wavelength);
            if (_media != null) copy.SetMedia(_media, _vertices!, _plane, _weights, _averaged);
            return copy;
        }

        // monitor.cpp::matrix_invert, symmetric complex tensor in Cartesian order.
        private readonly record struct Matrix(Complex X, Complex Y, Complex Z, Complex XY, Complex XZ, Complex YZ)
        {
            internal Matrix Invert()
            {
                var det = X*(Y*Z-YZ*YZ)-XY*(XY*Z-YZ*XZ)+XZ*(XY*YZ-Y*XZ);
                if (det == Complex.Zero) throw new ArithmeticException("介质张量不可逆。");
                var r = Complex.One/det;
                return new(r*(Y*Z-YZ*YZ), r*(X*Z-XZ*XZ), r*(X*Y-XY*XY),
                    r*(XZ*YZ-XY*Z), r*(XY*YZ-XZ*Y), r*(XY*XZ-X*YZ));
            }
        }

        // structure_chunk::get_chi1inv_at_pt. All rows refer to the same
        // native vertex index even though the Ez array has its z edge reversed.
        private Complex AtEdge(int axis, int index)
        {
            if (_inverse != null) return _inverse[axis][index];
            if (_media == null) return _poleInverse![_ids![axis][index]];
            int vertex = index + (axis == 2 ? _plane : 0);
            if (vertex >= _vertices!.Length || vertex < _plane) return Complex.One;
            int Id(int a) => _ids![a][vertex - (a == 2 ? _plane : 0)];
            NanoMeepMedium? Medium(int a, int b)
            {
                int key = a == b ? Id(a)-1 : _vertices[vertex];
                return (uint)key < _media.Length ? _media[key] : null;
            }
            double Weight(int a, int b) => _weights == null ? 0 :
                a != b ? _weights[3][vertex] : _weights[a][vertex-(a == 2 ? _plane : 0)];
            double Inv(int a, int b) => _averaged == null
                ? Medium(a,b)?.InverseAt(Weight(a,b))[a,b] ?? (a == b ? 1 : 0)
                : a == b ? _averaged[a][vertex-(a == 2 ? _plane : 0)] : _averaged[a+b+2][vertex];
            Complex Poles(int a, int b)
            {
                if (Medium(a,b) is not { } m)
                    return a == b ? Complex.One / _poleInverse![Id(a)] - 1 : Complex.Zero;
                Complex sum = default;
                double u = Weight(a,b);
                foreach (var pole in m.Electric) sum += pole.Chi(_frequency, (1-u)*pole.Sigma[a,b]);
                if (m.Grid != null)
                    foreach (var pole in m.Grid.Electric) sum += pole.Chi(_frequency, u*pole.Sigma[a,b]);
                return sum;
            }
            var eps = new Matrix(Inv(0,0), Inv(1,1), Inv(2,2), Inv(0,1), Inv(0,2), Inv(1,2)).Invert();
            var inverse = new Matrix(eps.X+Poles(0,0), eps.Y+Poles(1,1), eps.Z+Poles(2,2),
                eps.XY+Poles(0,1), eps.XZ+Poles(0,2), eps.YZ+Poles(1,2)).Invert();
            return axis switch { 0 => inverse.X, 1 => inverse.Y, _ => inverse.Z };
        }

        private DielectricMonitor(byte[][] ids, double wavelength)
        {
            _ids = ids;
            _poleInverse = new Complex[Fits.Length + 1];
            _poleInverse[0] = Complex.One;
            double f = _frequency = 1000 / wavelength;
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
                    entry += tap.Weight.Real * AtEdge(axis, tap.Index);
                trace += entry;
            }
            var eps = 3 / trace;
            if (!Complex.IsFinite(eps)) throw new ArithmeticException("场监视器出现非有限值，请检查网格和材料。");
            return eps;
        }
    }
}
