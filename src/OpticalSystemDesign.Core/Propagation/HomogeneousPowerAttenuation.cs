namespace OpticalSystemDesign.Core.Propagation;

/// <summary>Beer–Lambert power transmission for a homogeneous segment in millimetres.</summary>
public static class HomogeneousPowerAttenuation
{
    public static double Evaluate(double extinctionCoefficient, double wavelengthNanometers, double distanceMillimeters) =>
        EvaluateSegment(extinctionCoefficient, wavelengthNanometers, distanceMillimeters, false);

    // A virtual intermediate reference in the same medium only partitions the
    // path. Its signed exponent cancels the overlap in the following segment.
    internal static double EvaluateSegment(double extinctionCoefficient, double wavelengthNanometers,
        double distanceMillimeters, bool virtualReference)
    {
        if (!double.IsFinite(extinctionCoefficient) || extinctionCoefficient < 0 || !double.IsFinite(wavelengthNanometers)
            || wavelengthNanometers <= 0 || !double.IsFinite(distanceMillimeters))
            throw new ArgumentOutOfRangeException(nameof(extinctionCoefficient), "Attenuation requires finite passive k, positive wavelength and finite distance.");
        var wavelengthMicrometers = wavelengthNanometers / 1000.0;
        var length = virtualReference ? distanceMillimeters : Math.Abs(distanceMillimeters);
        var transmission = extinctionCoefficient == 0 ? 1 : Math.Exp((-4.0 * Math.PI * extinctionCoefficient * length * 1000.0) / wavelengthMicrometers);
        return double.IsFinite(transmission) ? transmission
            : throw new InvalidOperationException("Virtual reference transmission is outside the finite numeric range.");
    }
}
