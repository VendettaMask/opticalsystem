using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    public static bool RequiresSavedAnalysisContext(string code) => CanonicalType(code) is "XENC" or "XENF" or "FOUC" or "TOLR" or "IMAE" or "POPD" or "POPI" or "FICP" or "ZPLM";

    private static double EvaluateFoucaultReference(Optic optic)
    {
        var settings = optic.MeritAnalysisContext?.Foucault
            ?? throw new InvalidOperationException("Save Foucault settings and a reference shadowgram before evaluating FOUC.");
        settings.Validate();
        var reference = settings.Reference ?? throw new InvalidOperationException("FOUC requires a reference shadowgram.");
        var cache = ActiveEvaluationBatch.Value is { } batch ? batch.FoucaultDifferences ??= new() : null;
        var key = (optic, settings);
        if (cache?.TryGetValue(key, out var cached) == true) return cached;
        if (settings.FieldNumber > optic.Fields.Count || settings.WavelengthNumber > optic.Wavelengths.Count)
            throw new ArgumentException("Saved Foucault field or wavelength is unavailable.");
        var field = optic.Fields[settings.FieldNumber - 1];
        var normalized = FieldCoordinates.Normalize(optic.Fields, field.X, field.Y);
        var wavelength = settings.WavelengthNumber == 0 ? optic.Wavelengths[PrimaryWavelengthIndex(optic)]
            : optic.Wavelengths[settings.WavelengthNumber - 1];
        var result = FoucaultEngine.Compute(optic, normalized, wavelength, settings.Sampling, settings.Knife,
            settings.Position, settings.UsePolarization, settings.Propagation, settings.KnifeDistance,
            settings.ObservationDistance, settings.ObservationHalfWidth);
        var rms = reference.RmsDifference(result.Intensity);
        cache?.Add(key, rms);
        return rms;
    }

    private static double EvaluateExtendedSourceEnergy(Optic optic, MeritOperandDefinition definition)
    {
        var settings = optic.MeritAnalysisContext?.ExtendedSourceEnergy
            ?? throw new InvalidOperationException("Save Extended Source Encircled Energy settings before evaluating XENC/XENF.");
        settings.Validate();
        var type = ZemaxIntegerParameter(definition, 0, 1);
        if (type is < 1 or > 4)
            throw new NotSupportedException("XENC/XENF currently support circular, X/Y slit and square integration (Type 1..4).");
        var wave = ZemaxIntegerParameter(definition, 1, definition.Wavelength);
        if (wave < 0 || wave > optic.Wavelengths.Count) throw new ArgumentOutOfRangeException(nameof(definition), "Invalid wavelength.");
        var value = FiniteParameter(definition, 0, .8);
        var maximum = FiniteParameter(definition, 1, 0);
        if (maximum < 0) throw new ArgumentOutOfRangeException(nameof(definition), "Max Radius cannot be negative.");
        if (maximum == 0) maximum = settings.MaximumDistanceMicrometers;
        var distance = CanonicalType(definition.Type) == "XENC";
        if (distance ? value <= 0 || value >= 1 : value < 0)
            throw new ArgumentOutOfRangeException(nameof(definition), "Fraction must be strictly between zero and one; distance must be nonnegative.");
        var key = (optic, wave, (EnergyRegion)type, settings);
        var batch = ActiveEvaluationBatch.Value;
        var cache = batch is null ? null : batch.ExtendedSourceEnergy ??= new();
        GeometricEnergyDistribution? distribution = null;
        cache?.TryGetValue(key, out distribution);
        if (distribution is null)
        {
            distribution = new ExtendedSourceEncircledEnergyAnalysis(optic, settings.FieldSize, settings.SourceSampling,
                settings.RayCount, wavelengthNumber: wave, fieldNumber: settings.FieldNumber,
                reference: settings.Reference, sourceImage: settings.SourceImage, sourceName: settings.SourceName)
                .GenerateMetricDistribution((EnergyRegion)type);
            cache?.Add(key, distribution);
        }
        var slit = type is 2 or 3;
        if (distance)
        {
            var radius = distribution!.DistanceAtFraction(value);
            if (maximum > 0 && radius > maximum)
                throw new InvalidOperationException("The requested energy fraction is outside Max Radius.");
            return radius * (slit ? 2 : 1);
        }
        var halfWidth = value / (slit ? 2 : 1);
        if (maximum > 0 && halfWidth > maximum)
            throw new InvalidOperationException("The requested distance is outside Max Radius.");
        return distribution!.FractionAtDistance(halfWidth);
    }
}
