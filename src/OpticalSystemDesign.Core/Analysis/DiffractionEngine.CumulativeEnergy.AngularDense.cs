using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Core.Analysis;

public static partial class DiffractionEngine
{
    private sealed record AngularEnergyScale(int LogicalSize, double Pitch, double Step);

    private static AngularEnergyScale DenseAngularCumulativeEnergyScale(Optic optic,
        (double Hx, double Hy) field, IReadOnlyList<Wavelength> wavelengths, int sampling)
    {
        var longest = wavelengths.MaxBy(w => w.Micrometers)!;
        var shortest = wavelengths.Min(w => w.Micrometers);
        var minimumProjection = wavelengths.Select(w => ImageSpaceAnalysisSupport.AfocalFftPupilAspectStretch(
            optic, field, w, optic.RayAimingEnabled)).Min(a => Math.Min(a.X, a.Y));
        if (!(minimumProjection > 0) || !double.IsFinite(minimumProjection))
            throw new AnalysisDataUnavailableException("Diffraction Encircled Energy", "no finite projected angular pupil");
        // Spend this tier on actual pupil density. Every wavelength retains
        // complete projected support, instead of the native sqrt(N) expansion.
        var extent = 1.25 * longest.Micrometers / shortest / minimumProjection;
        var step = 2 * extent / (sampling - 2d);
        var logical = checked(8 * sampling);
        if (logical > MaximumBoundedFourierTransformSize)
            throw new ArgumentOutOfRangeException(nameof(sampling));
        var diameter = ImageSpaceAnalysisSupport.AfocalDiffractionPupilDiameterMillimeters(optic);
        if (!(diameter > 0)) throw new AnalysisDataUnavailableException("Diffraction Encircled Energy", "no finite exit pupil");
        return new(logical, 2 * longest.Micrometers / (diameter * logical * step), step);
    }

    private static PupilGridSpecification DenseAngularCumulativeEnergyGrid(Optic optic,
        (double Hx, double Hy) field, Wavelength wave, Wavelength longest, int sampling, double baseStep)
    {
        var aspect = ImageSpaceAnalysisSupport.AfocalFftPupilAspectStretch(optic, field, wave, optic.RayAimingEnabled);
        var step = wave.Micrometers / longest.Micrometers * baseStep;
        return new(sampling, true, true, step * aspect.X * (sampling / 2d - 1))
        {
            ExplicitCoordinateStep = step * aspect.X,
            ExplicitCoordinateStepY = step * aspect.Y
        };
    }
}
