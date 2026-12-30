// NanoComp/mpb v1.11.1 src/maxwell/maxwell.c, NanoComp/meep v1.25.0
// src/mpb.cpp, src/dft.cpp. Copyright (C) 1999-2022 Massachusetts
// Institute of Technology. GPL-2.0-or-later. See third_party/meep.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

public sealed record NanoModeCoefficient(NanoFieldComponent Polarization, Complex Forward,
    Complex Backward, double GroupVelocity);

internal sealed partial class NanoFdtd
{
    // maxwell_set_planewave + fields::get_eigenmode(dp), specialized
    // to g=(0,0,0), k=(0,0,f), axis=X, vacuum. The constant G=0 Fourier
    // coefficient is the entire periodic field. MPB fixes the largest
    // real H component positive and Meep multiplies it by 2/sqrt(|vg|).
    private readonly record struct VacuumMode(double Frequency, double Z, double Width, double Height, bool OddY)
    {
        internal int E => OddY ? 1 : 0;
        internal int H => OddY ? 3 : 4;
        internal double GroupVelocity => 1;
        internal double Sign => OddY ? -1 : 1;

        // mpb.cpp::eigenmode_amplitude, including the phase on displaced
        // Yee planes. Position and lattice extents are in Meep length units.
        internal Complex Amplitude(int component, double z)
        {
            double phase = 2 * Math.PI * Frequency * (z - Z);
            double h = 2 / Math.Sqrt(Math.Abs(GroupVelocity)) / Math.Sqrt(Width * Height);
            return (component == E ? Sign : component == H ? 1 : 0) * h * Complex.FromPolarCoordinates(1, phase);
        }
    }

    private sealed partial class FiniteYee
    {
        private sealed partial class SurfaceRecorder
        {
            // dft.cpp::process_dft_component and get_overlap, then
            // mpb.cpp::get_eigenmode_coefficients, multiplicity one.
            private NanoModeCoefficient Project(bool oddY)
            {
                var m = new VacuumMode(1000 / _settings.Wavelength, _settings.Z / 1000,
                    _settings.Width / 1000, _settings.Height / 1000, oddY);
                (Complex Signal, Complex Self) Overlap(int c, int other)
                {
                    Complex signal = 0, self = 0;
                    foreach (var site in _yee[c])
                    {
                        double z = site.Position[2];
                        var weight = site.Weight * Complex.Conjugate(m.Amplitude(other, z));
                        signal += weight * site.Value;
                        self += weight * m.Amplitude(c, z);
                    }
                    return (m.Sign * signal, m.Sign * self);
                }
                var e = Overlap(m.E, m.H);
                var h = Overlap(m.H, m.E);
                var norm = .5 * (e.Self + h.Self);
                double scale = Math.Sqrt(1 / (norm == Complex.Zero ? 1 : norm.Magnitude));
                return new((NanoFieldComponent)m.E, .5 * (e.Signal + h.Signal) * scale,
                    .5 * (e.Signal - h.Signal) * scale, m.GroupVelocity);
            }
        }
    }
}
