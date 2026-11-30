using System.Numerics;
using System.Text.Json.Serialization;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Geometric phase is independent of Jones axes and interface polarization phase.</summary>
public sealed record NonSequentialScalarPhase(double PhaseRadians, double WavelengthNanometers, string CoherenceGroup, double RefractiveIndex)
{
    internal void Validate()
    {
        if (!double.IsFinite(PhaseRadians) || Math.Abs(PhaseRadians) > Math.PI || !double.IsFinite(WavelengthNanometers) || WavelengthNanometers <= 0
            || !double.IsFinite(RefractiveIndex) || RefractiveIndex <= 0 || string.IsNullOrWhiteSpace(CoherenceGroup)
            || CoherenceGroup.Length > 128 || CoherenceGroup.Any(char.IsControl))
            throw new InvalidDataException("Invalid scalar geometric phase or coherence identity.");
    }
}

public readonly record struct NonSequentialComplexScalar(double Real, double Imaginary)
{
    [JsonIgnore] public Complex Value => new(Real, Imaginary);
    public static NonSequentialComplexScalar From(Complex value) => new(value.Real, value.Imaginary);
}

public sealed record NonSequentialScalarCoherentModeFrame(string CoherenceGroup,
    IReadOnlyList<NonSequentialComplexScalar> Field, double SummedRayAmplitudes, long HitCount);

internal sealed record NonSequentialScalarPhaseSource(double InitialPhaseRadians, double WavelengthNanometers, string CoherenceGroup)
{
    internal NonSequentialScalarPhase At(double opticalPathMillimeters, double refractiveIndex)
    {
        var wave = WavelengthNanometers * 1e-6;
        return new(Math.IEEERemainder(InitialPhaseRadians + 2 * Math.PI * Math.IEEERemainder(opticalPathMillimeters, wave) / wave, 2 * Math.PI),
            WavelengthNanometers, CoherenceGroup, refractiveIndex);
    }
}
