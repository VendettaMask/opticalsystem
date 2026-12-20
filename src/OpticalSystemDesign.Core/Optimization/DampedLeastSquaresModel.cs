namespace OpticalSystemDesign.Core.Optimization;

internal static partial class DampedLeastSquaresSearch
{
    // MINPACK-style nondecreasing column norms. Only a freshly evaluated
    // Jacobian can change this scale, never a tentative rank-one approximation.
    internal static void UpdateScales(double[,] jacobian, double[] scales)
    {
        for (var j = 0; j < scales.Length; j++)
        {
            var norm = 0.0;
            for (var i = 0; i < jacobian.GetLength(0); i++)
                norm = double.Hypot(norm, jacobian[i, j]);
            scales[j] = Math.Max(scales[j], Math.Max(1e-6, norm));
        }
    }

    // Nielsen's smooth gain-ratio update.
    internal sealed class Damping
    {
        private double _multiplier = 2;
        internal double Value { get; private set; } = 1e-3;

        internal void Accept(double gain)
        {
            var x = 2 * Math.Clamp(gain, 0, 1) - 1;
            Value = Math.Clamp(Value * Math.Max(1.0 / 3, 1 - x * x * x), 1e-12, 1e12);
            _multiplier = 2;
        }

        internal void Reject()
        {
            Value = Math.Min(1e12, Value * _multiplier);
            _multiplier = Math.Min(1e12, 2 * _multiplier);
        }
    }

    private static double GainRatio(Jacobian jacobian, OptimizationEvaluation before,
        OptimizationEvaluation after, double[] step)
    {
        // Feasibility has priority in Accept(). A move can reduce a hard
        // constraint while temporarily increasing the objective.
        if (before.ConstraintError > 1e-16 && after.ConstraintError < before.ConstraintError * (1 - 1e-6))
            return ReductionRatio(jacobian.Constraints, before.ConstraintResiduals, after.ConstraintResiduals, step);
        return ReductionRatio(jacobian.Objective, before.ObjectiveResiduals, after.ObjectiveResiduals, step);
    }

    internal static double ReductionRatio(double[,] jacobian, double[] before, double[] after, double[] step)
    {
        var change = Multiply(jacobian, step);
        double actual = 0, predicted = 0;
        for (var i = 0; i < change.Length; i++)
        {
            // Difference of squares for the true residual and its linearization.
            actual += (before[i] - after[i]) * (before[i] + after[i]);
            predicted -= change[i] * (2 * before[i] + change[i]);
        }
        var ratio = actual / predicted;
        return predicted > 0 && double.IsFinite(ratio) ? ratio : 0;
    }

    // Minimum-change Broyden update in the solver's scaled variables.
    // The caller discards this matrix if the correction cannot be represented.
    internal static bool TrySecant(double[,] jacobian, double[] before, double[] after, double[] step)
    {
        var squared = step.Sum(x => x * x);
        if (!(squared > 0) || !double.IsFinite(squared)) return false;
        var delta = Multiply(jacobian, step);
        for (var i = 0; i < delta.Length; i++)
        {
            var adjustment = (after[i] - before[i] - delta[i]) / squared;
            for (var j = 0; j < step.Length; j++)
            {
                jacobian[i, j] += adjustment * step[j];
                if (!double.IsFinite(jacobian[i, j])) return false;
            }
        }
        return true;
    }
}
