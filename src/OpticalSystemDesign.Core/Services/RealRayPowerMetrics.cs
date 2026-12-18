using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Core.Services;

public sealed record DirectionalRayPower(double TangentialPerMillimeter, double SagittalPerMillimeter,
    double YPerMillimeter, double XPerMillimeter)
{
    public double Select(int direction) => direction switch
    {
        4 => TangentialPerMillimeter,
        5 => SagittalPerMillimeter,
        6 => YPerMillimeter,
        7 => XPerMillimeter,
        _ => throw new NotSupportedException("Directional real-ray power currently supports Data 4..7 and EFL 13..16.")
    };
}

/// <summary>Signed meridional angular response to physical entrance position, independent of back focal distance.</summary>
public static class RealRayPowerMetrics
{
    public static DirectionalRayPower Compute(Optic optic, int surfaceNumber, int wavelengthNumber,
        double hx, double hy, double px, double py)
    {
        if (new[] { hx, hy, px, py }.Any(value => !double.IsFinite(value) || Math.Abs(value) > 1)
            || wavelengthNumber < 1 || wavelengthNumber > optic.Wavelengths.Count)
            throw new ArgumentOutOfRangeException(nameof(hx));
        var surfaces = optic.SurfaceGroup.Items;
        var end = surfaceNumber == 0 ? surfaces.Count - 1 : surfaces.ToList().FindIndex(surface => surface.Number == surfaceNumber);
        if (end < 1) throw new ArgumentOutOfRangeException(nameof(surfaceNumber));
        if (surfaces.Take(end + 1).Any(surface => surface.IsReflective))
            throw new NotSupportedException("Directional ray power currently requires a transmitting system.");
        var wavelength = optic.Wavelengths[wavelengthNumber - 1].Nanometers;
        if (surfaces[1].MaterialBefore is GradientIndexMaterial || surfaces[end].MaterialAfter is GradientIndexMaterial
            || Math.Abs(surfaces[1].MaterialBefore.RefractiveIndex(wavelength) - 1) > 1e-12
            || Math.Abs(surfaces[end].MaterialAfter.RefractiveIndex(wavelength) - 1) > 1e-12)
            throw new NotSupportedException("Directional ray power currently requires unit-index input and output media.");
        var maximum = FieldCoordinates.MaximumRadius(optic.Fields);
        var transfer = RealRayDifferentialTransport.Compute(optic, surfaces[1].Number, surfaces[end].Number,
            wavelengthNumber, hx * maximum, hy * maximum, px, py);
        var frame = transfer.Input;
        var objectFrame = surfaces[0].CoordinateSystem;
        var objectZ = objectFrame.ToGlobalDirection(new(0, 0, 1));
        var tangent = frame.Z * RealRayDifferentialTransport.Dot(frame.Z, objectZ) - objectZ;
        if (tangent.Length <= 1e-12) tangent = objectFrame.ToGlobalDirection(new(0, 1, 0));
        tangent = Project(tangent);
        var sagittal = RealRayDifferentialTransport.Cross(tangent, frame.Z);
        return new(Power(tangent), Power(sagittal), Power(objectFrame.ToGlobalDirection(new(0, 1, 0))),
            Power(objectFrame.ToGlobalDirection(new(1, 0, 0))));

        Vector3D Project(Vector3D axis) => RealRayDifferentialTransport.Unit(axis - frame.Z * RealRayDifferentialTransport.Dot(axis, frame.Z));
        double Power(Vector3D axis)
        {
            var direction = Project(axis);
            var x = RealRayDifferentialTransport.Dot(direction, frame.X);
            var y = RealRayDifferentialTransport.Dot(direction, frame.Y);
            // Retain both off-diagonal responses. This is the response in the corresponding
            // meridional direction, not a radial norm or a discarded-coupling approximation.
            return -(x * (transfer[2, 0] * x + transfer[2, 1] * y)
                + y * (transfer[3, 0] * x + transfer[3, 1] * y));
        }
    }
}
