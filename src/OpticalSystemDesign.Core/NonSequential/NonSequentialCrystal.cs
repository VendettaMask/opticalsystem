using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;
using static OpticalSystemDesign.Core.Materials.OpticalIndexEllipsoid;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Lossless dielectric half space at a single wavelength, expressed in world axes.</summary>
internal readonly record struct CrystalMedium(double OrdinaryIndex, double ExtraordinaryIndex, Vector3D Axis)
{
    internal static CrystalMedium Isotropic(double index) => new(index, index, new(0, 0, 1));
    internal bool IsCrystal => OrdinaryIndex != ExtraordinaryIndex;
    internal OpticalIndexEllipsoid Ellipsoid(bool extraordinary) =>
        new(Axis, OrdinaryIndex, ExtraordinaryIndex, extraordinary);
}

internal readonly record struct CrystalRay(bool Reflected, bool Extraordinary, Vector3D Direction,
    double PhaseIndex, double Fraction, NonSequentialFieldState Field);

/// <summary>Spatially separated uniaxial modes. The NSC power convention uses
/// phase-index Fresnel coefficients at ray incidence, followed by normalization
/// across all output modes. The propagation index is k dot unit energy direction.</summary>
internal static class NonSequentialCrystal
{
    private readonly record struct Mode(Vector3D K, Vector3D Direction);

    internal static IReadOnlyList<CrystalRay> Split(CrystalMedium from, bool extraordinary, CrystalMedium to,
        Vector3D incoming, Vector3D normal, NonSequentialFieldState field, double? idealTransmission)
    {
        incoming = Unit(incoming);
        normal = Unit(normal);
        if (Dot(normal, incoming) < 0) normal = -normal;
        var k = from.Ellipsoid(extraordinary).Momentum(incoming);
        var tangent = k - Dot(k, normal) * normal;
        var cosine = Math.Min(1, Dot(normal, incoming));
        var reflectedOrdinary = Solve(from, false, -1);
        var reflectedExtra = from.IsCrystal ? Solve(from, true, -1) : reflectedOrdinary;
        var ordinary = Solve(to, false, 1);
        var extra = to.IsCrystal ? Solve(to, true, 1) : ordinary;
        var result = new List<CrystalRay>(4);
        var split = Distinct(ordinary, extra);
        var reflectSplit = Distinct(reflectedOrdinary, reflectedExtra);
        // If the reflected pair coincides on the optic axis, keep the incident
        // mode identity. Only an isotropic input needs a mixed reflected index.
        var reflectionIndex = !reflectSplit && extraordinary ? extra.K.Length : ordinary.K.Length;
        if (split && !from.IsCrystal && idealTransmission is null)
        {
            // Unresolved reflected polarization sees the mode-weighted permittivity.
            var transported = field.Apply(incoming, ordinary.Direction, normal, 1, 1).State;
            var weight = ProjectedPower(transported, Basis(ordinary, to, false).Projection);
            reflectionIndex = Math.Sqrt(weight * Dot(ordinary.K, ordinary.K)
                + (1 - weight) * Dot(extra.K, extra.K));
        }
        Add(true, false, reflectedOrdinary, reflectedOrdinary, from, reflectSplit, reflectionIndex);
        if (reflectSplit) Add(true, true, reflectedOrdinary, reflectedExtra, from, true, extra.K.Length);
        Add(false, false, ordinary, ordinary, to, split, ordinary.K.Length);
        if (split) Add(false, true, ordinary, extra, to, true, extra.K.Length);
        var sum = result.Sum(r => r.Fraction);
        if (!(sum > 0) || !double.IsFinite(sum)) throw new ArithmeticException("双折射出射场通量退化。");
        for (var i = 0; i < result.Count; ++i)
            result[i] = result[i] with { Fraction = result[i].Fraction / sum };
        return result;

        Mode Solve(CrystalMedium medium, bool isExtra, int sign)
        {
            var ellipsoid = medium.Ellipsoid(isExtra);
            var momentum = ellipsoid.SolveMomentum(tangent, normal, sign)
                ?? throw new NotSupportedException("晶体界面的倏逝波尚未实现。");
            return new(momentum, Unit(ellipsoid.Apply(momentum)));
        }

        void Add(bool reflected, bool isExtra, Mode reference, Mode mode, CrystalMedium medium,
            bool project, double index)
        {
            var coefficients = idealTransmission is { } t
                ? Ideal(k.Length, index, t)
                : FresnelPower.Evaluate(k.Length, index, cosine);
            var (output, fraction) = field.Apply(incoming, reference.Direction, normal,
                reflected ? coefficients.ReflectionS : coefficients.TransmissionS,
                reflected ? coefficients.ReflectionP : coefficients.TransmissionP);
            if (fraction == 0) return;
            if (project)
            {
                var (projection, electric) = Basis(mode, medium, isExtra);
                var weight = ProjectedPower(output, projection);
                if (weight == 0) return;
                // D is transverse to the wave vector. E is transverse to the
                // energy flow and may have a longitudinal phase component.
                var e = ComplexElectricField.FromReal(electric / Math.Sqrt(weight));
                output = output with
                {
                    First = NonSequentialComplexVector.From(e * output.First.Field.Dot(projection)),
                    Second = NonSequentialComplexVector.From(e * output.Second.Field.Dot(projection))
                };
                fraction *= weight;
            }
            result.Add(new(reflected, isExtra, mode.Direction, Dot(mode.K, mode.Direction), fraction, output));
        }
    }

    private static bool Distinct(Mode a, Mode b) =>
        (a.K - b.K).Length > 1e-14 || (a.Direction - b.Direction).Length > 1e-14;

    private static (Vector3D Projection, Vector3D Electric) Basis(Mode mode, CrystalMedium medium, bool extra)
    {
        var ordinary = Unit(Cross(mode.K, medium.Axis));
        return extra ? (Unit(Cross(mode.K, ordinary)), Unit(Cross(mode.Direction, ordinary))) : (ordinary, ordinary);
    }

    private static double ProjectedPower(NonSequentialFieldState field, Vector3D projection)
    {
        var u = field.First.Field.Dot(projection).Magnitude;
        var v = field.Second.Field.Dot(projection).Magnitude;
        return u * u + v * v;
    }

    private static FresnelPowerCoefficients Ideal(double from, double to, double t)
    {
        var r = (from > to ? 1 : -1) * Math.Sqrt(1 - t);
        return new(r, -r, Math.Sqrt(t), Math.Sqrt(t), false);
    }

    private static Vector3D Unit(Vector3D v) => double.IsFinite(v.Length) && v.Length > 0 ? v / v.Length
        : throw new ArithmeticException("双折射方向向量无效。");
    private static Vector3D Cross(Vector3D a, Vector3D b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
