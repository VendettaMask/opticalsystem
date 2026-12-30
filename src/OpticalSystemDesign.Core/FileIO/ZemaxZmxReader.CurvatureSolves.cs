using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.FileIO;

internal static partial class ZemaxZmxReader
{
    private sealed record ZemaxCurvatureSolve(int Code, double Value);

    private static void ApplyCurvatureSolves(Optic optic, IReadOnlyList<ZemaxSurface> configuredSurfaces,
        IReadOnlyList<string> glassCatalogs)
    {
        // These imported paraxial solves are defined for a centered standard
        // prescription. Other solve/geometry contracts retain their stored data.
        if (configuredSurfaces.Any(surface => surface.Type != "STANDARD")) return;
        var wavelength = (optic.Wavelengths.FirstOrDefault(wave => wave.IsPrimary)
            ?? optic.Wavelengths.First()).Micrometers;
        var stop = optic.SurfaceGroup.Items.ToList().FindIndex(surface => surface.IsStop);
        for (var index = 1; index < configuredSurfaces.Count - 1; index++)
        {
            var source = configuredSurfaces[index];
            if (source.CurvatureSolve is not { } solve) continue;
            if (stop < 0 || index <= stop || optic.SurfaceGroup.Items[index].IsReflective
                || solve.Code == 11 && !HasIndependentPupilDiameter(optic)) continue;
            if (SolveRadius(optic, index, solve, wavelength) is not { } radius) continue;
            source.Radius = radius;
            var converted = ConvertSurfaces(optic, configuredSurfaces, glassCatalogs);
            InstallConvertedSurfaces(optic, converted);
        }
    }

    private static double? SolveRadius(Optic optic, int index, ZemaxCurvatureSolve solve, double wavelength)
    {
        var target = solve.Code == 2 ? solve.Value
            : 1 / (solve.Value * optic.Paraxial.EstimateEntrancePupilDiameter());
        if (!double.IsFinite(target))
            throw new InvalidDataException($"Zemax curvature solve on surface {optic.SurfaceGroup.Items[index].Number} has an invalid target.");
        var current = Metric();
        // Preserve already solved serialized prescriptions. Re-evaluate
        // when aperture/configuration changes invalidate their stored value.
        if (Math.Abs(current - target) <= 1e-12 * Math.Max(Math.Abs(target), 1e-12)) return null;
        var surface = optic.SurfaceGroup.Items[index];
        var storedRadius = surface.Radius;
        double zero;
        double unit;
        try
        {
            Tolerancing.SurfaceFormPerturbation.SetBaseRadius(surface, 0);
            zero = Metric();
            Tolerancing.SurfaceFormPerturbation.SetBaseRadius(surface, 1);
            unit = Metric();
        }
        finally { Tolerancing.SurfaceFormPerturbation.SetBaseRadius(surface, storedRadius); }
        var response = unit - zero;
        // A slope solve usually adjusts an already close stored solution.
        // Solve its increment so subtraction of the large zero-curvature
        // response does not lose the small aperture-induced correction.
        var curvature = solve.Code == 2
            ? (storedRadius == 0 ? 0 : 1 / storedRadius) + (target - current) / response
            : (target - zero) / response;
        if (!double.IsFinite(curvature) || response == 0)
            throw new InvalidDataException($"Zemax curvature solve on surface {optic.SurfaceGroup.Items[index].Number} is singular.");
        return curvature == 0 ? 0 : 1 / curvature;

        double Metric() => solve.Code == 2
            ? optic.Paraxial.MarginalRay(wavelength).Slopes[index][0]
            : optic.Paraxial.EstimateOpticalPower();
    }

    // The solved surface follows the stop. A floating stop determines the entrance pupil
    // from the optics before it, independently of this surface's optical power.
    private static bool HasIndependentPupilDiameter(Optic optic) =>
        optic.Aperture.Kind is ApertureKind.EntrancePupilDiameter or ApertureKind.FloatByStopSize;

    private static ZemaxCurvatureSolve? ActiveCurvatureSolve(Optic optic, int i, int stop)
    {
        var surface = optic.SurfaceGroup.Items[i];
        if (surface.ParaxialSolves is not { } settings || surface.IsReflective
            || surface.RadiusVariable || stop < 0 || i <= stop) return null;
        return settings.MarginalSlope is { } slope ? new(2, slope)
            : settings.FNumber is { } f && HasIndependentPupilDiameter(optic)
                ? new(11, f) : null;
    }

    internal static string? ToleranceSolveName(Optic optic, int number, bool radius)
    {
        var surfaces = optic.SurfaceGroup.Items;
        if (number < 0 || number >= surfaces.Count - 1 || surfaces[number].ParaxialSolves is null) return null;
        var surface = surfaces[number];
        if (!radius) return !surface.ThicknessVariable && surface.ParaxialSolves?.MarginalHeight is not null
            ? "边缘光线高度求解 (MAZH)" : null;
        return ActiveCurvatureSolve(optic, number, surfaces.ToList().FindIndex(s => s.IsStop)) switch
        {
            { Code: 11 } solve => $"F/{solve.Value:G6} 曲率求解",
            { Code: 2 } => "边缘光线斜率求解",
            _ => null
        };
    }

    // Apply the same dependencies to live trial surfaces without rebuilding the
    // prescription: a rebuild would discard alignment, glass and form errors.
    internal static double ParaxialImageGap(Optic optic)
    {
        var wavelength = (optic.Wavelengths.FirstOrDefault(w => w.IsPrimary) ?? optic.Wavelengths.First()).Micrometers;
        return SolveMarginalHeight(optic, optic.SurfaceGroup.Items.Count - 2,
            new ZemaxMarginalRayHeightSolve(0, 0), wavelength);
    }

    internal static void ApplyToleranceSolves(Optic optic, IReadOnlySet<int>? compensatedGaps,
        IReadOnlySet<int>? frozenRadii, IReadOnlySet<int>? frozenGaps)
    {
        var surfaces = optic.SurfaceGroup.Items;
        if (!surfaces.Any(s => s.ParaxialSolves is not null)) return;
        var wavelength = (optic.Wavelengths.FirstOrDefault(w => w.IsPrimary)
            ?? optic.Wavelengths.First()).Micrometers;
        var stop = surfaces.ToList().FindIndex(s => s.IsStop);
        for (var i = 1; i < surfaces.Count - 1; i++)
        {
            var surface = surfaces[i];
            if (frozenRadii?.Contains(surface.Number) == true) continue;
            var solve = ActiveCurvatureSolve(optic, i, stop);
            if (solve != null && SolveRadius(optic, i, solve, wavelength) is { } radius)
                Tolerancing.SurfaceFormPerturbation.SetBaseRadius(surface, radius);
        }

        for (var i = 0; i < surfaces.Count - 1; i++)
        {
            var surface = surfaces[i];
            if (surface.ParaxialSolves is not { MarginalHeight: { } height } settings
                || surface.ThicknessVariable || compensatedGaps?.Contains(surface.Number) == true
                || frozenGaps?.Contains(surface.Number) == true) continue;
            var gap = SolveMarginalHeight(optic, i, new ZemaxMarginalRayHeightSolve(height, settings.PupilZone), wavelength);
            optic.SurfaceGroup.SetAxialGap(surface.Number, gap);
        }
    }
}
