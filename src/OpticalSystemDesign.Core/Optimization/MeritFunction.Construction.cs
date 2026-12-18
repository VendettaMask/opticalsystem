using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Phase;

namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private static double EvaluateConstructionMerit(Optic optic, MeritOperandDefinition definition)
    {
        var construction = ZemaxIntegerParameter(definition, 0, 1); var row = ZemaxIntegerParameter(definition, 1, 0);
        if (construction < 1 || row < 0) throw new ArgumentOutOfRangeException(nameof(definition), "CMFV requires Cons#>=1 and Op#>=0.");
        var holograms = optic.SurfaceGroup.Items.Select(surface => surface.InteractionModel)
            .OfType<DiffractivePhaseInteractionModel>().Select(model => model.Profile).OfType<ConstructedHologramPhaseProfile>().ToArray();
        var index = (construction - 1) / 2;
        if (index >= holograms.Length) throw new ArgumentOutOfRangeException(nameof(definition), "CMFV construction hologram does not exist.");
        var system = holograms[index].CreateConstructionSystem((construction - 1) % 2 + 1);
        if (row > system.MeritFunctionOperands.Count) throw new ArgumentOutOfRangeException(nameof(definition), "CMFV construction operand row does not exist.");
        var definitions = system.MeritFunctionOperands;
        if (row > 0)
        {
            var value = EvaluateAll(system, definitions)[row - 1];
            if (!string.IsNullOrEmpty(value.Error) || !double.IsFinite(value.Value))
                throw new InvalidOperationException($"CMFV construction {construction}, row {row}: {value.Error}");
            return value.Value;
        }
        if (definitions.Count == 0 || !definitions.Any(d => d.Enabled && d.Weight != 0))
            throw new InvalidOperationException("CMFV construction system has no weighted merit function.");
        // The same formal Core residual builder preserves ordered row controls, boundary
        // targets, hard constraints and normalization. Public whole-function value is RMS.
        var problem = new OptimizationProblem();
        foreach (var operand in CreateToleranceResiduals(system, definitions)) problem.AddOperand(operand);
        var merit = problem.SumSquared();
        return double.IsFinite(merit) && merit >= 0 ? Math.Sqrt(merit) : throw new InvalidOperationException("CMFV construction merit is not finite.");
    }
}
