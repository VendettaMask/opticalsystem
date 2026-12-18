namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluateSineCondition(Optic optic, MeritOperandDefinition definition)
    {
        var wave = ZemaxIntegerParameter(definition, 0, definition.Wavelength);
        var zone = FiniteParameter(definition, 0, 0);
        if (zone != 0) throw new NotSupportedException("OSCD currently supports the Welford definition (Zone=0). The all-real-ray Shack zonal definition is not connected.");
        return optic.Paraxial.SineConditionOffense(ResolveWavelength(optic, wave).Micrometers);
    }
}
