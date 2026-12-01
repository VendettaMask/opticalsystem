using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluateFiberCoupling(Optic optic, MeritOperandDefinition definition)
    {
        var sampling = ZemaxIntegerParameter(definition, 0, 1);
        var wave = ZemaxIntegerParameter(definition, 1, 1);
        var field = IntegerDataParameter(definition, 0, 1);
        var ignoreSource = IntegerDataParameter(definition, 1, 1);
        var sourceNa = FiniteParameter(definition, 2, .1); var receiverNa = FiniteParameter(definition, 3, .1);
        var data = IntegerDataParameter(definition, 4, 0); var polarization = IntegerDataParameter(definition, 5, 0);
        if (sampling is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(definition), "FICL Samp must be 1..5 (32..512 squared).");
        if (data is < 0 or > 5 || polarization != 0)
            throw new NotSupportedException("FICL supports explicit settings Data=0..5, Pol=0; saved-CFG and polarized modes are not connected.");
        var settings = new SingleModeFiberCouplingSettings(1 << (sampling + 4), wave, field, ignoreSource != 0,
            sourceNa, receiverNa, (data & 1) != 0);
        var cache = ActiveEvaluationBatch.Value is { } batch ? batch.FiberCouplingResults ??= new() : null;
        SingleModeFiberCouplingResult? result = null; var key = (optic, settings); cache?.TryGetValue(key, out result);
        if (result is null) { result = SingleModeFiberCouplingEngine.Compute(optic, settings); cache?.Add(key, result); }
        return data switch { 0 or 1 => result.TotalCoupling, 2 or 3 => result.Amplitude.Real, _ => result.Amplitude.Imaginary };
    }
}
