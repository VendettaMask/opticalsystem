using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluateGhostRay(Optic optic, MeritOperandDefinition definition)
    {
        var type = CanonicalType(definition.Type);
        if (type == "GPIM")
            return GhostParaxialMetrics.PupilImage(optic, ZemaxIntegerParameter(definition, 0, -1),
                ZemaxIntegerParameter(definition, 1, -1), IntegerDataParameter(definition, 0, 0));
        if (type is "GPSX" or "GPSY")
        {
            var position = GhostParaxialMetrics.RayPosition(optic, ZemaxIntegerParameter(definition, 0, definition.Surface),
                ZemaxIntegerParameter(definition, 1, definition.Wavelength), FiniteParameter(definition, 0, 0),
                FiniteParameter(definition, 1, 0), FiniteParameter(definition, 2, 0), FiniteParameter(definition, 3, 0));
            return type == "GPSX" ? position.X : position.Y;
        }
        var angle = CanonicalType(definition.Type) == "GAOI";
        var first = ZemaxIntegerParameter(definition, 0, definition.Surface);
        var second = ZemaxIntegerParameter(definition, 1, definition.Wavelength);
        var target = angle ? IntegerDataParameter(definition, 0, 0) : 0;
        var setVig = angle ? IntegerDataParameter(definition, 1, 0) : 0;
        if (setVig is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(definition), "SetVig must be 0 or 1.");
        var offset = angle ? 2 : 0;
        var hx = FiniteParameter(definition, offset, 0); var hy = FiniteParameter(definition, offset + 1, 0);
        var px = FiniteParameter(definition, offset + 2, 0); var py = FiniteParameter(definition, offset + 3, 0);
        var key = (optic, first, second, target, setVig == 1, hx, hy, px, py);
        var cache = ActiveEvaluationBatch.Value is { } batch ? batch.GhostRays ??= new() : null;
        GhostRayResult? result = null; cache?.TryGetValue(key, out result);
        if (result is null)
        {
            result = GhostRayMetrics.Trace(optic, first, second, hx, hy, px, py, target, setVig == 1);
            cache?.Add(key, result);
        }
        return CanonicalType(definition.Type) switch
        {
            "GPRT" => result.UnpolarizedTransmission,
            "GPRX" => result.ImageLocalPosition.X,
            "GPRY" => result.ImageLocalPosition.Y,
            _ => result.IncidenceDegrees
        };
    }
}
