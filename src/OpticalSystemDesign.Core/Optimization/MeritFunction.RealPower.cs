using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluateRealPower(Optic optic, MeritOperandDefinition definition)
    {
        var surface = ZemaxIntegerParameter(definition, 0, 0); var wave = ZemaxIntegerParameter(definition, 1, 1);
        var data = IntegerDataParameter(definition, 0, 4); var efl = data is >= 9 and <= 17;
        var direction = efl ? data - 9 : data;
        if (direction is < 4 or > 7)
            throw new NotSupportedException("POWF/POWP currently support directional Data 4..7 and EFL 13..16; ring aggregates are not verified.");
        var hx = FiniteParameter(definition, 1, 0); var hy = FiniteParameter(definition, 2, 0);
        var pupil = CanonicalType(definition.Type) == "POWP";
        var px = pupil ? FiniteParameter(definition, 3, 0) : 0; var py = pupil ? FiniteParameter(definition, 4, 0) : 0;
        var key = (optic, surface, wave, hx, hy, px, py);
        var cache = ActiveEvaluationBatch.Value is { } batch ? batch.RealRayPowers ??= new() : null;
        DirectionalRayPower? result = null; cache?.TryGetValue(key, out result);
        if (result is null) { result = RealRayPowerMetrics.Compute(optic, surface, wave, hx, hy, px, py); cache?.Add(key, result); }
        var power = result.Select(direction);
        if (!efl) return 1000 * power;
        if (Math.Abs(power) <= 1e-12) throw new InvalidOperationException("Near-zero directional power has no numerically resolved finite EFL.");
        return 1 / power / optic.LensLengthUnit.Millimeters();
    }
}
