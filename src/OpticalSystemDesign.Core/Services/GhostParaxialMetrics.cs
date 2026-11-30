using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.Services;

public static class GhostParaxialMetrics
{
    public static Vector3D RayPosition(Optic optic, int first, int second, double hx, double hy, double px, double py)
    {
        Validate(optic);
        foreach (var value in new[] { hx, hy, px, py })
            if (!double.IsFinite(value) || Math.Abs(value) > 1) throw new ArgumentOutOfRangeException(nameof(hx));
        var ghost = Prepare(optic, first, second);
        var wavelength = Primary(optic);
        var x = optic.Paraxial.TraceNormalizedPupil(hx, [px], wavelength);
        var y = optic.Paraxial.TraceNormalizedPupil(hy, [py], wavelength);
        var z = ObjectConjugate.IsInfinite(optic.SurfaceGroup.Items[0])
            ? optic.SurfaceGroup.Items[1].CoordinateSystem.Origin.Z : optic.SurfaceGroup.Items[0].CoordinateSystem.Origin.Z;
        var result = ghost.Paraxial.TraceGeneric([x.Heights[0][0], y.Heights[0][0]], [x.Slopes[0][0], y.Slopes[0][0]], z, wavelength);
        return new(result.Heights[^1][0], result.Heights[^1][1], ghost.SurfaceGroup.Items[^1].CoordinateSystem.Origin.Z);
    }

    public static double PupilImage(Optic optic, int first, int second, int mode)
    {
        Validate(optic);
        if (first < -1 || first == 0 || second < -1 || second == 0 || mode is < 0 or > 2)
            throw new ArgumentOutOfRangeException(nameof(first));
        var surfaces = optic.SurfaceGroup.Items; var wave = Primary(optic); var count = 0;
        if (first != -1 && (first < 2 || first >= surfaces.Count - 1)
            || second != -1 && (second < 1 || second >= surfaces.Count - 2)
            || first != -1 && second != -1 && first <= second)
            throw new ArgumentOutOfRangeException(nameof(first), "Invalid ghost pupil bounce pair.");
        var worst = 0d;
        for (var a = 2; a < surfaces.Count - 1; a++)
            for (var b = 1; b < a; b++)
            {
                if ((first != -1 && first != a) || (second != -1 && second != b)) continue;
                if (surfaces.Single(s => s.IsStop).Number >= a) continue;
                if (!IndexChange(surfaces[a]) || !IndexChange(surfaces[b])) continue;
                if (++count > 20000) throw new InvalidOperationException("Ghost pupil combinations exceed the evaluation budget.");
                ComputationCancellation.ThrowIfCancellationRequested();
                var ghost = Prepare(optic, a, b); double value;
                if (mode == 1)
                {
                    var launch = optic.Paraxial.TraceNormalizedPupil(0, [1d], wave);
                    var z = ObjectConjugate.IsInfinite(surfaces[0]) ? surfaces[1].CoordinateSystem.Origin.Z : surfaces[0].CoordinateSystem.Origin.Z;
                    var trace = ghost.Paraxial.TraceGeneric([launch.Heights[0][0]], [launch.Slopes[0][0]], z, wave);
                    var height = trace.Heights[^1][0]; var slope = trace.Slopes[^1][0];
                    value = slope == 0 ? 0 : height == 0 ? double.PositiveInfinity : Math.Abs(slope / height);
                }
                else
                {
                    var stop = ghost.SurfaceGroup.Items.Single(s => s.IsStop);
                    // Two basis rays from the aperture plane produce A/B/C/D using
                    // the formal paraxial engine with actual reflected path order.
                    var trace = ghost.Paraxial.TraceGeneric([1d, 0d], [0d, 1d], stop.CoordinateSystem.Origin.Z,
                        wave, stop.Number + 1);
                    var aa = trace.Heights[^1][0]; var bb = trace.Heights[^1][1];
                    var cc = trace.Slopes[^1][0]; var dd = trace.Slopes[^1][1];
                    value = mode == 0 ? dd == 0 ? 0 : bb == 0 ? double.PositiveInfinity : Math.Abs(dd / bb)
                        : dd == 0 ? throw new InvalidOperationException("The ghost pupil is at infinity; finite magnification is undefined.")
                        : Math.Abs(aa - bb * cc / dd) * 2
                            * Math.Abs(optic.Paraxial.MarginalRay(wave).Heights[stop.Number][0]) / optic.Aperture.Value;
                }
                if (!double.IsFinite(value)) throw new InvalidOperationException("A ghost pupil or image lies on the image surface.");
                worst = Math.Max(worst, value);
            }
        return worst;

        bool IndexChange(OpticalSurface surface) => Math.Abs(surface.MaterialBefore.RefractiveIndex(wave * 1000)
            - surface.MaterialAfter.RefractiveIndex(wave * 1000)) > 1e-12;
    }

    private static Optic Prepare(Optic optic, int first, int second)
    {
        var ghost = GhostRayMetrics.Build(optic, first, second).Optic;
        // The scalar paraxial index array describes outgoing propagation media.
        // Reflection stays in the incident material; the physical Jones builder
        // separately retains both interface media for Fresnel amplitudes.
        foreach (var surface in ghost.SurfaceGroup.Items.Where(surface => surface.IsReflective))
            surface.MaterialAfter = surface.MaterialBefore.Clone();
        return ghost;
    }

    private static double Primary(Optic optic) => (optic.Wavelengths.FirstOrDefault(w => w.IsPrimary)
        ?? optic.Wavelengths.First()).Micrometers;

    private static void Validate(Optic optic)
    {
        GhostRayMetrics.ValidateSystem(optic);
        foreach (var surface in optic.SurfaceGroup.Items)
        {
            var frame = surface.CoordinateSystem;
            if (surface.Geometry is not (PlaneGeometry or StandardGeometry) || Math.Abs(frame.Origin.X) > 1e-12
                || Math.Abs(frame.Origin.Y) > 1e-12 || Math.Abs(frame.RotationXDegrees) > 1e-12
                || Math.Abs(frame.RotationYDegrees) > 1e-12 || Math.Abs(frame.RotationZDegrees) > 1e-12)
                throw new NotSupportedException("Paraxial ghost data currently require centered standard/plane surfaces.");
        }
        if (optic.Fields.Any(field => field.VignetteDecenterX != 0 || field.VignetteDecenterY != 0
            || field.VignetteFactorX != 0 || field.VignetteFactorY != 0 || field.VignetteAngleDegrees != 0))
            throw new NotSupportedException("Paraxial ghost data currently require zero field vignetting factors.");
    }
}
