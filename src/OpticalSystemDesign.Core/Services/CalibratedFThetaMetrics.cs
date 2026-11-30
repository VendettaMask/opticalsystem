using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Services;

public sealed record CalibratedFThetaResult(double MaximumPercent, double MaximumMillimeters,
    double CalibratedScaleMillimetersPerRadian);

/// <summary>Minimax relative calibration over the positive Y field fan. The absolute result uses
/// the same calibration. This local convention does not certify a vendor's private fit or sampling.</summary>
public static class CalibratedFThetaMetrics
{
    public static CalibratedFThetaResult Compute(Optic optic, int wavelengthNumber)
    {
        if (optic.ImageSpaceAfocal || optic.FieldDefinition != FieldDefinitionKind.Angle
            || !ObjectConjugate.IsInfinite(optic.SurfaceGroup.Items[0]))
            throw new NotSupportedException("Calibrated F-theta requires an infinite object, angular fields and a focal image.");
        if (wavelengthNumber < 1 || wavelengthNumber > optic.Wavelengths.Count) throw new ArgumentOutOfRangeException(nameof(wavelengthNumber));
        foreach (var surface in optic.SurfaceGroup.Items)
        {
            var frame = surface.CoordinateSystem;
            if (surface.Geometry is not (PlaneGeometry or StandardGeometry or EvenAsphereGeometry or OddAsphereGeometry or ForbesQGeometry)
                || Math.Abs(frame.Origin.X) > 1e-12 || Math.Abs(frame.Origin.Y) > 1e-12
                || Math.Abs(frame.RotationXDegrees) > 1e-12 || Math.Abs(frame.RotationYDegrees) > 1e-12
                || surface.IsReflective || surface.MaterialBefore is GradientIndexMaterial || surface.MaterialAfter is GradientIndexMaterial
                || surface.InteractionModel is not (RefractiveReflectiveInteractionModel or ParaxialLensInteractionModel)
                || surface.InteractionModel is ParaxialLensInteractionModel lens && lens.PowerX != lens.PowerY)
                throw new NotSupportedException("Calibrated F-theta currently requires centered rotationally symmetric homogeneous transmission optics.");
        }
        if (optic.SurfaceGroup.Items[^1].Geometry is not PlaneGeometry)
            throw new NotSupportedException("Calibrated F-theta requires a plane image surface.");
        var maximumDegrees = optic.Fields.Select(field => Math.Abs(field.Y)).DefaultIfEmpty().Max();
        if (!double.IsFinite(maximumDegrees) || maximumDegrees <= 0 || maximumDegrees >= 89)
            throw new ArgumentOutOfRangeException(nameof(optic), "A nonzero Y field below 89 degrees is required.");
        var maximum = maximumDegrees * Math.PI / 180;
        var wavelength = optic.Wavelengths[wavelengthNumber - 1].Micrometers;
        var request = TraceRequest.IncidentSurface(optic.SurfaceGroup.Items.Count - 1) with { ComputeOpticalPhase = false };
        var image = optic.SurfaceGroup.Items[^1];
        var origin = Height(0);
        double Actual(double theta) => Height(theta) - origin;
        var near = maximum * 1e-5;
        var axial = (Actual(near) - Actual(-near)) / (2 * near);
        var finer = (Actual(near / 2) - Actual(-near / 2)) / near;
        if (!double.IsFinite(axial) || Math.Abs(finer - axial) > 1e-7 * Math.Max(1, Math.Abs(finer)) || Math.Abs(finer) < 1e-12)
            throw new InvalidOperationException("The axial F-theta scale is singular or did not converge.");
        double Ratio(double theta) => theta <= near / 2 ? finer : Actual(theta) / theta;
        var previous = Scan(128);
        for (var sampling = 256; sampling <= 2048; sampling *= 2)
        {
            var current = Scan(sampling);
            if (Math.Abs(current.MaximumPercent - previous.MaximumPercent) <= 1e-7
                && Math.Abs(current.MaximumMillimeters - previous.MaximumMillimeters) <= 1e-9 * Math.Max(1, Math.Abs(current.CalibratedScaleMillimetersPerRadian)))
                return current;
            previous = current;
        }
        throw new InvalidOperationException("The full-field calibrated distortion extrema did not converge.");

        double Height(double theta)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            var rays = optic.SequentialRayTracer.RayGenerator.GenerateAtPhysicalField(0, theta * 180 / Math.PI,
                0, 0, wavelength, optic.RayAimingEnabled);
            using var trace = optic.SequentialRayTracer.Trace(rays, request);
            if (!trace.TryGetSample(0, optic.SurfaceGroup.Items.Count - 1, out var sample) || sample.Vignetted || sample.Intensity <= 0)
                throw new InvalidOperationException("A chief ray in the calibrated distortion fan does not reach the image.");
            var height = image.CoordinateSystem.ToLocalPoint(sample.Position).Y;
            return double.IsFinite(height) ? height : throw new ArithmeticException("Nonfinite chief-ray height.");
        }

        CalibratedFThetaResult Scan(int sampling)
        {
            var ratios = Enumerable.Range(0, sampling + 1).Select(i => Ratio(maximum * i / sampling)).ToArray();
            var low = ratios.Min(); var high = ratios.Max();
            for (var i = 1; i < sampling; i++)
            {
                var a = maximum * (i - 1) / sampling; var b = maximum * (i + 1) / sampling;
                if (ratios[i] < ratios[i - 1] && ratios[i] < ratios[i + 1]) low = Math.Min(low, -Maximize(theta => -Ratio(theta), a, b));
                if (ratios[i] > ratios[i - 1] && ratios[i] > ratios[i + 1]) high = Math.Max(high, Maximize(Ratio, a, b));
            }
            if (low * high <= 0) throw new InvalidOperationException("The calibrated field fan changes magnification sign.");
            var scale = .5 * (low + high);
            var percent = 100 * Math.Abs((high - low) / (high + low));
            double Deviation(double theta) => Math.Abs(Actual(theta) - scale * theta);
            var deviations = Enumerable.Range(0, sampling + 1).Select(i => Deviation(maximum * i / sampling)).ToArray();
            var absolute = deviations.Max();
            for (var i = 1; i < sampling; i++)
                if (deviations[i] > deviations[i - 1] && deviations[i] > deviations[i + 1])
                    absolute = Math.Max(absolute, Maximize(Deviation, maximum * (i - 1) / sampling, maximum * (i + 1) / sampling));
            return new(percent, absolute, scale);
        }
    }

    private static double Maximize(Func<double, double> value, double a, double b)
    {
        const double ratio = .6180339887498948482;
        var c = b - ratio * (b - a); var d = a + ratio * (b - a); var fc = value(c); var fd = value(d);
        for (var i = 0; i < 48; i++)
            if (fc > fd) { b = d; d = c; fd = fc; c = b - ratio * (b - a); fc = value(c); }
            else { a = c; c = d; fc = fd; d = a + ratio * (b - a); fd = value(d); }
        return Math.Max(fc, fd);
    }
}
