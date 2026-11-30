using System.Numerics;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Services;

public sealed record SkewGaussianBeamData(double Size, double Waist, double WaistToSurface,
    double PhaseRadius, double SemiDivergenceRadians);

/// <summary>First-order Gaussian transport about the actual chief ray, including oblique refraction.</summary>
public static class SkewGaussianBeamMetrics
{
    public static SkewGaussianBeamData Compute(Optic optic, int startSurface, int endSurface,
        int wavelengthNumber, int fieldNumber, double surfaceToWaist, double signedWaist)
    {
        if (!double.IsFinite(surfaceToWaist) || !double.IsFinite(signedWaist) || signedWaist == 0)
            throw new ArgumentOutOfRangeException(nameof(signedWaist));
        var surfaces = optic.SurfaceGroup.Items;
        var start = surfaces.ToList().FindIndex(s => s.Number == startSurface);
        var end = surfaces.ToList().FindIndex(s => s.Number == endSurface);
        if (start < 1 || end < start || wavelengthNumber < 1 || wavelengthNumber > optic.Wavelengths.Count
            || fieldNumber < 1 || fieldNumber > optic.Fields.Count)
            throw new ArgumentOutOfRangeException(nameof(startSurface), "Invalid skew-beam surface, wavelength or field.");
        var wavelength = optic.Wavelengths[wavelengthNumber - 1].Micrometers;
        var field = optic.Fields[fieldNumber - 1];
        var fine = RealRayDifferentialTransport.Compute(optic, startSurface, endSurface, wavelengthNumber,
            field.X, field.Y, axes: RayTransferAxes.PupilMarginals);
        // A scalar X/Y q parameter cannot represent a coupled transverse mode.
        // Do not silently discard cross-axis power or return a paraxial surrogate.
        for (var row = 0; row < 4; row++)
            for (var column = 0; column < 4; column++)
                if (row % 2 != column % 2 && Math.Abs(fine[row, column]) > 2e-6)
                    throw new NotSupportedException("Skew Gaussian transport currently requires uncoupled moving X/Y axes.");
        var axis = signedWaist < 0 ? 0 : 1;
        if (surfaces[start].MaterialBefore is Materials.GradientIndexMaterial
            || (surfaces[end].IsReflective ? surfaces[end].MaterialBefore : surfaces[end].MaterialAfter) is Materials.GradientIndexMaterial)
            throw new NotSupportedException("Skew Gaussian boundary planes must be in homogeneous media.");
        var nIn = PositiveIndex(surfaces[start].MaterialBefore.RefractiveIndex(wavelength * 1000));
        var nOut = PositiveIndex((surfaces[end].IsReflective ? surfaces[end].MaterialBefore : surfaces[end].MaterialAfter)
            .RefractiveIndex(wavelength * 1000));
        var lambda = wavelength / 1000;
        var waist = Math.Abs(signedWaist);
        var q = new Complex(-surfaceToWaist, Math.PI * nIn * waist * waist / lambda);
        q = (fine[axis, axis] * q + fine[axis, axis + 2])
            / (fine[axis + 2, axis] * q + fine[axis + 2, axis + 2]);
        if (!double.IsFinite(q.Real) || !double.IsFinite(q.Imaginary) || q.Imaginary <= 0)
            throw new InvalidOperationException("Invalid skew Gaussian complex beam parameter.");
        var w0 = Math.Sqrt(lambda * q.Imaginary / (Math.PI * nOut));
        return new(w0 * q.Magnitude / q.Imaginary, w0, q.Real,
            q.Real == 0 ? double.PositiveInfinity : (q.Real * q.Real + q.Imaginary * q.Imaginary) / q.Real,
            w0 / q.Imaginary);

    }

    private static double PositiveIndex(double n) => double.IsFinite(n) && n > 0 ? n
        : throw new NotSupportedException("Skew Gaussian transport requires a real positive homogeneous boundary index.");

}
