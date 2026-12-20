using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Optimization;

internal static partial class DampedLeastSquaresSearch
{
    // Madsen, Nielsen & Tingleff, §3.4. Once LM makes little progress on
    // nonzero residuals, use fresh gradients to model the missing curvature.
    // A failed acceleration leaves the LM model and damping untouched.
    internal sealed class CurvatureModel(double[] scales)
    {
        private readonly double[,] _inverse = new double[scales.Length, scales.Length];
        private double[]? _lastPosition;
        private double[]? _lastGradient;
        private int _failures;
        internal bool Exhausted => _failures >= 3;

        internal bool TryAccelerate(OptimizationProblem problem, double[] current,
            OptimizationEvaluation evaluation, double[,] jacobian, ref int invalidTrials,
            out double[] position, out OptimizationEvaluation trial)
        {
            position = current;
            trial = evaluation;
            var gradient = new double[current.Length];
            for (int i = 0; i < gradient.Length; i++)
                for (int j = 0; j < evaluation.ObjectiveResiduals.Length; j++)
                    gradient[i] += jacobian[j, i] * evaluation.ObjectiveResiduals[j];

            var previous = _lastPosition;
            var previousGradient = _lastGradient;
            _lastPosition = current;
            _lastGradient = gradient;
            if (previous is null || previousGradient is null)
            {
                for (int i = 0; i < current.Length; i++) _inverse[i, i] = 1 / (scales[i] * scales[i]);
                return false;
            }

            _failures++;
            var s = new double[current.Length];
            var y = new double[current.Length];
            for (int i = 0; i < s.Length; i++)
            {
                s[i] = current[i] - previous[i];
                y[i] = gradient[i] - previousGradient[i];
            }
            double sy = Dot(s, y);
            if (!double.IsFinite(sy) || !(sy > 1e-10 * Math.Sqrt(Dot(y, y) * Dot(s, s)))) return false;
            // Inverse BFGS on the half sum of squares, with H0 = diag(D^-2).
            var hy = Multiply(_inverse, y);
            var factor = 1 + Dot(y, hy) / sy;
            for (int i = 0; i < s.Length; i++)
                for (int j = 0; j < s.Length; j++)
                    _inverse[i, j] += (factor * s[i] * s[j] - s[i] * hy[j] - hy[i] * s[j]) / sy;

            var direction = Multiply(_inverse, gradient);
            if (!direction.All(double.IsFinite))
            {
                _failures = 3;
                return false;
            }
            // Bounded Armijo backtracking. Merit is twice the model objective.
            for (double alpha = 1; alpha >= .125; alpha *= .5)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var proposed = current.Select((v, i) => v - alpha * direction[i]).ToArray();
                if (!proposed.All(double.IsFinite)) continue;
                var candidate = ToActualScaledVector(problem, proposed);
                var slope = 0.0;
                for (int i = 0; i < s.Length; i++) slope += gradient[i] * (candidate[i] - current[i]);
                if (!(slope < 0) || !double.IsFinite(slope)) continue;
                try
                {
                    var updated = problem.EvaluateAtScaled(candidate);
                    if (Accept(evaluation, updated) && updated.Merit <= evaluation.Merit + 2e-4 * slope)
                    {
                        position = candidate;
                        trial = updated;
                        _failures = 0;
                        return true;
                    }
                }
                catch (OptimizationEvaluationException) { invalidTrials++; }
            }
            return false;
        }

        private static double Dot(double[] a, double[] b)
        {
            double result = 0;
            for (int i = 0; i < a.Length; i++) result += a[i] * b[i];
            return result;
        }
    }
}
