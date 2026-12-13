using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Analysis;

internal static class FinitePencilPupil
{
    public static double Distance(Optic optic, double? wave = null) =>
        Measure(optic, wave)?.Z ?? (wave.HasValue ? optic.Paraxial.EstimateExitPupilLocation(wave.Value)
            : optic.Paraxial.EstimateExitPupilLocation());

    public static (double Z, double Diameter)? Measure(Optic optic, double? wave = null)
    {
        // Finite field and normalized-height probes define the observed
        // pupil. They are kept separate from the vertex ABCD derivative.
        const double angularProbeDegrees = 1e-4;
        const double pupilProbe = 1e-3;
        var surfaces = optic.SurfaceGroup.Items;
        // A hyperboloid approaches its limiting cone when transverse height
        // exceeds |R| / sqrt(-1-k). Only consider unresolved vertex regions.
        if (optic.ImageSpaceAfocal || optic.FieldDefinition != FieldDefinitionKind.Angle
            || !ObjectConjugate.IsInfinite(surfaces.FirstOrDefault())
            || !surfaces.Any(s => s.Geometry is StandardGeometry { Conic: < -1 } g &&
                Math.Abs(g.Radius) < pupilProbe * Math.Abs(s.SemiDiameter) * Math.Sqrt(-1 - g.Conic))
            || !surfaces.All(DiffractionEngine.IsCenteredRefractingSurface))
            return null;
        var tracer = optic.SequentialRayTracer;
        var lambda = wave ?? (optic.Wavelengths.FirstOrDefault(w => w.IsPrimary)
            ?? optic.Wavelengths.First()).Micrometers;
        var frame = surfaces[^1].CoordinateSystem;
        (double Height, double Slope)? Probe(double fieldDegrees, double py)
        {
            var bundle = tracer.RayGenerator.GenerateAtPhysicalField(0, fieldDegrees, 0, py, lambda, optic.RayAimingEnabled);
            var hit = tracer.TraceFinalSamples(bundle).Single();
            if (hit is null || hit.Vignetted) return null;
            var u = frame.ToLocalDirection(hit.Direction);
            if (Math.Abs(u.Z) <= 1e-12) return null;
            return (frame.ToLocalPoint(hit.Position).Y, u.Y / u.Z);
        }
        (double Height, double Slope)? Difference(double f, double p)
        {
            if (Probe(f, p) is not { } a || Probe(-f, -p) is not { } b) return null;
            return (a.Height - b.Height, a.Slope - b.Slope);
        }
        // A smooth pencil halves in angular spread with each halving of
        // field. An effectively conical vertex retains a finite spread.
        if (Difference(angularProbeDegrees, 0) is not { } full || Math.Abs(full.Slope) <= 1e-15
            || Difference(angularProbeDegrees / 2, 0) is not { } half || half.Slope / full.Slope <= .75
            || Difference(angularProbeDegrees / 4, 0) is not { } quarter || quarter.Slope / half.Slope <= .75
            || Difference(0, pupilProbe) is not { } marginal)
            return null;
        var z = -full.Height / full.Slope;
        var diameter = Math.Abs((marginal.Height + z * marginal.Slope) / pupilProbe);
        return double.IsFinite(z) && double.IsFinite(diameter) && diameter > 0 ? (z, diameter) : null;
    }
}
