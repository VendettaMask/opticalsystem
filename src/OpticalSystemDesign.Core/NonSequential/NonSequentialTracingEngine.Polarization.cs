using System.Numerics;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private static (double Fraction, NonSequentialFieldState? Field) MirrorResponse(NonSequentialObjectParameters parameters,
        BranchState state, Vector3D direction, Vector3D normal, IMaterial incident, bool physicalPower)
    {
        Complex rs = -Complex.One, rp = Complex.One;
        if (parameters.MirrorSubstrate is { } substrate && (physicalPower || state.Field is not null))
        {
            var f = FresnelPower.EvaluateHomogeneousPower(
                new(incident.RefractiveIndex(state.Ray.WavelengthNanometers), incident.ExtinctionCoefficient(state.Ray.WavelengthNanometers)),
                new(substrate.RefractiveIndex, substrate.ExtinctionCoefficient), Math.Clamp(Math.Abs(Dot(state.Ray.Direction, normal)), 1e-15, 1));
            rs = f.ReflectionS; rp = f.ReflectionP;
        }
        if (state.Field is { } field)
        {
            var result = field.Apply(state.Ray.Direction, direction, normal, rs, rp);
            // A perfect reflector is exactly unitary. Basis transport may
            // accumulate roundoff in its norm; it cannot change ray power.
            return (parameters.MirrorSubstrate is null ? 1 : result.Fraction, result.State);
        }
        return ((rs.Magnitude * rs.Magnitude + rp.Magnitude * rp.Magnitude) / 2, null);
    }

    private static (NonSequentialFieldState? R, NonSequentialFieldState? T, double Reflection, double Transmission) InterfaceFields(
        BranchState state, Vector3D normal, Vector3D reflection, Vector3D transmission, IMaterial before, IMaterial after,
        bool tir, ICoatingModel? coating = null, bool reverse = false, double? idealTransmission = null, bool realFilmPorts = false,
        bool zeroPhaseTable = false)
    {
        if (state.Field is not { } field) throw new InvalidOperationException("Missing polarization state.");
        var wave = state.Ray.WavelengthNanometers; var n1 = before.RefractiveIndex(wave); var n2 = after.RefractiveIndex(wave);
        var k1 = before.ExtinctionCoefficient(wave); var k2 = after.ExtinctionCoefficient(wave);
        if (k1 / n1 > 1e-6 || k2 / n2 > 1e-6) throw new NotSupportedException("Strongly absorbing/inhomogeneous Jones ray transport needs a vector wave model.");
        var context = new SurfaceInteractionContext(normal, n1, n2, wave, false, IncidentDirection: state.Ray.Direction,
            ExtinctionCoefficientBefore: k1, ExtinctionCoefficientAfter: k2);
        Complex rs, rp, ts, tp;
        if (idealTransmission is { } transmittance && !tir)
        {
            // IDEAL convention: zero transmission phase, reflection changes sign
            // on the lower-to-higher-index boundary. The p basis reverses on reflection.
            var amplitude = (zeroPhaseTable || n1 > n2 ? 1 : -1) * Math.Sqrt(1 - transmittance);
            rs = amplitude; rp = -amplitude; ts = tp = Math.Sqrt(transmittance);
        }
        else if (coating is null or NoneCoatingModel)
        {
            var f = FresnelPower.EvaluateHomogeneousPower(new(n1, k1), new(n2, k2), Math.Clamp(Math.Abs(Dot(state.Ray.Direction, normal)), 1e-15, 1));
            rs = f.ReflectionS; rp = f.ReflectionP; ts = f.TransmissionS; tp = f.TransmissionP;
            if (tir && idealTransmission.HasValue)
            {
                // Lossless ideal coatings specify unit TIR power. Bulk attenuation
                // has already been accounted for along the incident segment.
                rs /= rs.Magnitude;
                rp /= rp.Magnitude;
            }
        }
        else if (coating is CoherentMultilayerCoating film)
        {
            // Tabulated transparent NSC glasses supply bulk extinction separately.
            // The lossless exterior ports of an imported dielectric stack use the
            // real ray indices. Keep the original propagation loss on every segment.
            if (realFilmPorts)
                context = context with { ExtinctionCoefficientBefore = 0, ExtinctionCoefficientAfter = 0 };
            if (reverse) film = new(film.Layers.Reverse());
            var r = film.EvaluateJones(context with { IsReflective = true }); rs = r.S; rp = r.P;
            var t = tir ? new CoatingJonesPower(Complex.Zero, Complex.Zero) : film.EvaluateJones(context); ts = t.S; tp = t.P;
        }
        else throw new NotSupportedException("This coating supplies power only, not physical Jones amplitudes/phases.");
        var rState = field.Apply(state.Ray.Direction, reflection, normal, rs, rp);
        var tState = tir ? (State: field, Fraction: 0d) : field.Apply(state.Ray.Direction, transmission, normal, ts, tp);
        if (rState.Fraction + tState.Fraction > 1 + 1e-10) throw new ArithmeticException("Non-passive polarized boundary.");
        // The table is lossless and identical in both polarizations. In particular
        // its endpoints must not become spurious split branches from basis roundoff.
        if (zeroPhaseTable && idealTransmission is { } tPower && !tir)
            return (rState.State, tState.State, 1 - tPower, tPower);
        return (rState.State, tState.State, rState.Fraction, tState.Fraction);
    }
}
