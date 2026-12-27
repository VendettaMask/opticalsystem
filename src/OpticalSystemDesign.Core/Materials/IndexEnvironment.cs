namespace OpticalSystemDesign.Core.Materials;

// OpticStudio 2026 R1, Environment / Index of Refraction Computation.
// The supplied wavelengths and all tracing indices are relative to the system air.
internal readonly record struct IndexEnvironment(bool Enabled, double Celsius, double Atmospheres)
{
    internal const double AirTemperatureCoefficient = 3.4785e-3;
    internal static double AirTemperatureFactor(double celsius) => 1 + (celsius - 15) * AirTemperatureCoefficient;

    internal static double AirRefractivityAt15(double wavelengthSquared) =>
        (6432.8 + 2949810 * wavelengthSquared / (146 * wavelengthSquared - 1)
            + 25540 * wavelengthSquared / (41 * wavelengthSquared - 1)) * 1e-8;

    internal static double AirIndex(double micrometers, double celsius, double pressure)
    {
        if (pressure == 0) return 1;
        var refractivity = AirRefractivityAt15(micrometers * micrometers);
        var n = 1 + pressure * (refractivity / AirTemperatureFactor(celsius));
        if (!double.IsFinite(n) || n <= 0)
            throw new InvalidOperationException("Air dispersion is undefined at this wavelength and environment.");
        return n;
    }

    internal IMaterial Bind(IMaterial material)
    {
        if (material is CatalogGlassMaterial glass) return glass.InEnvironment(this);
        if (material is AirMaterial air) return air.InEnvironment(this);
        if (material is UniaxialMaterial crystal)
        {
            var ordinary = Bind(crystal.Ordinary);
            var extraordinary = Bind(crystal.Extraordinary);
            if (ordinary != crystal.Ordinary || extraordinary != crystal.Extraordinary)
                return new UniaxialMaterial(ordinary, extraordinary, crystal.Axis, crystal.TraceExtraordinary, crystal.ParaxialIgnore);
        }
        return material;
    }
}

// AGF TD order. Capture coefficients by value, independent of later catalog edits.
internal readonly record struct ThermalIndexData(double D0, double D1, double D2, double E0, double E1, double Ltk, double ReferenceCelsius)
{
    internal static ThermalIndexData? Read(OpticalGlassDefinition? data)
    {
        var td = data?.ThermalCoefficients;
        if (td is not { Count: >= 7 } || !td.Take(7).All(double.IsFinite)
            || !Domain.OpticalEnvironment.IsValidTemperature(td[6])) return null;
        return new(td[0], td[1], td[2], td[3], td[4], td[5], td[6]);
    }

    internal double AbsoluteChange(double n, double micrometers, double celsius)
    {
        var dt = celsius - ReferenceCelsius;
        if (dt == 0) return 0;
        var polynomial = D0 + dt * (D1 + dt * D2);
        if (E0 != 0 || E1 != 0)
        {
            var denominator = micrometers * micrometers - Ltk * Math.Abs(Ltk);
            if (Math.Abs(denominator) < 1e-12)
                throw new InvalidOperationException("Thermal index data has a pole at the requested wavelength.");
            polynomial += (E0 + E1 * dt) / denominator;
        }
        return (n * n - 1) / (2 * n) * dt * polynomial;
    }
}
