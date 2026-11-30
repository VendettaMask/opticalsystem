using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluateReasonableGlass(Optic optic, MeritOperandDefinition definition)
    {
        var first = ZemaxIntegerParameter(definition, 0, 1); var last = ZemaxIntegerParameter(definition, 1, first);
        if (first != last) throw new NotSupportedException("RGLA currently requires one model-glass surface per row; range aggregation is not verified.");
        if (!double.IsFinite(definition.Target) || definition.Target < 0) throw new ArgumentOutOfRangeException(nameof(definition));
        var model = ResolveSurface(optic, first).MaterialAfter as ModelGlassMaterial
            ?? throw new NotSupportedException("RGLA requires an actual model-glass material.");
        var cache = ActiveEvaluationBatch.Value is { } batch ? batch.GlassMaps ??= new() : null;
        IReadOnlyList<GlassMapCoordinates>? coordinates = null; cache?.TryGetValue(optic, out coordinates);
        if (coordinates is null) { coordinates = ReasonableGlassMetrics.CatalogCoordinates(optic.Materials); cache?.Add(optic, coordinates); }
        return Math.Max(definition.Target, ReasonableGlassMetrics.NearestDistance(model, coordinates,
            FiniteParameter(definition, 0, 0), FiniteParameter(definition, 1, 0), FiniteParameter(definition, 2, 0)));
    }
}
