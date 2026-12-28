using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Tolerancing;

/// <summary>
/// Axial focus of a planar detector. Centroid-relative ray coordinates are affine in
/// the last gap. Their lengths are nonlinear, even when the sum of squares is quadratic.
/// </summary>
internal static class RadialImageFocus
{
    internal static bool TryOptimize(OptimizationProblem problem, double nominalShift, int cycles, CancellationToken token)
    {
        if (problem.Variables.Count != 1 || problem.Operands.Count < 2 || problem.Operands.Count % 2 != 0)
            return false;
        for (var i = 0; i < problem.Operands.Count; i += 2)
        {
            var x = problem.Operands[i];
            var y = problem.Operands[i + 1];
            if (x.Name != "TRCX" || y.Name != "TRCY" || x.Weight <= 0 || x.Weight != y.Weight
                || x.Target != 0 || y.Target != 0) return false;
        }

        var variable = problem.Variables[0];
        double Bound(double x) => Math.Clamp(x, variable.LowerBound, variable.UpperBound);
        var origin = Bound(variable.Value + nominalShift);
        var probe = Bound(origin * 1.01);
        if (probe == origin) probe = Bound(origin * .99);
        if (!(origin > 0) || Math.Abs(probe - origin) < 1e-10) return false;

        OptimizationEvaluation Trace(double gap)
        {
            token.ThrowIfCancellationRequested();
            return problem.EvaluateAtScaled([variable.Scaler.ToScaled(gap)]);
        }

        var first = Trace(origin);
        var rays = first.ObjectiveResiduals;
        double[] slopes;
        try { slopes = Trace(probe).ObjectiveResiduals; }
        catch (OptimizationEvaluationException) { return false; }
        double linear = 0, quadratic = 0;
        for (var i = 0; i < rays.Length; i++)
        {
            slopes[i] = (slopes[i] - rays[i]) / (probe - origin);
            linear += rays[i] * slopes[i];
            quadratic += slopes[i] * slopes[i];
        }
        if (!(quadratic > 0) || !double.IsFinite(quadratic)) return false;
        var constant = first.Merit;
        double Merit(double gap)
        {
            var delta = gap - origin;
            return Math.Sqrt(Math.Max(0, constant + delta * (2 * linear + delta * quadratic)));
        }

        // One orthogonal descent cycle on RMS, followed by the requested radial DLS cycles.
        var current = Search(Merit, origin, variable.LowerBound, variable.UpperBound, token);
        for (int cycle = 0; cycle < cycles; cycle++)
        {
            token.ThrowIfCancellationRequested();
            var before = Merit(current);
            if (before == 0) break;
            var step = Math.Max(Math.Abs(current) * 1e-6, 1e-10);
            if (current + step > variable.UpperBound) step = -step;
            if (Merit(current + step) > before * (1 + 1e-7)) step *= -.05;
            step = Bound(current + step) - current;
            if (step == 0) break;

            double gradient = 0, normal = 0;
            var shift = current - origin;
            for (int i = 0; i < rays.Length; i += 2)
            {
                var x = rays[i] + shift * slopes[i];
                var y = rays[i + 1] + shift * slopes[i + 1];
                var radius = Math.Sqrt(x * x + y * y);
                var nextX = x + step * slopes[i];
                var nextY = y + step * slopes[i + 1];
                var derivative = (Math.Sqrt(nextX * nextX + nextY * nextY) - radius) / step;
                gradient += derivative * radius;
                normal += derivative * derivative;
            }
            if (!(normal > 0)) break;
            var correction = gradient / normal;
            var candidate = Bound(current - correction / 1.005);
            if (Merit(candidate) >= before)
            {
                candidate = Bound(current - .1 * correction);
                if (Merit(candidate) >= before) break;
            }
            current = candidate;
        }

        // Re-trace before committing. Aperture clipping or a non-affine solve can invalidate the model.
        double actual;
        try { actual = Math.Sqrt(Trace(current).Merit); }
        catch (OptimizationEvaluationException) { return false; }
        if (!double.IsFinite(actual) || actual > Math.Sqrt(constant)
            || Math.Abs(actual - Merit(current)) > 1e-10 * (1 + actual)) return false;
        problem.SetScaledVariableVector([variable.Scaler.ToScaled(current)]);
        return true;
    }

    // Bracket in units of one percent of the initial spacing. The relative stopping
    // test is on displacement, not the much larger absolute image distance.
    internal static double Search(Func<double, double> merit, double origin, double minimum, double maximum,
        CancellationToken token)
    {
        const double golden = 1.618034, fraction = .381966;
        double step = origin * .01;
        double Position(double t) => Math.Clamp(origin + step * t, minimum, maximum);
        double F(double t) => merit(Position(t));
        double a = 0, b = 1;
        double fa = F(a), fb = F(b);
        if (fb > fa || Position(a) == Position(b))
        {
            (a, b) = (b, a);
            (fa, fb) = (fb, fa);
        }
        double c = b + golden * (b - a);
        double fc = F(c);
        for (int i = 0; fc < fb && i < 32; i++)
        {
            token.ThrowIfCancellationRequested();
            var candidate = Vertex(a, fa, b, fb, c, fc);
            if ((candidate - b) * (c - candidate) > 0)
            {
                var value = F(candidate);
                if (value < fc) { a = b; b = candidate; fb = value; break; }
                if (value > fb) { c = candidate; break; }
            }
            (a, b, c) = (b, c, c + golden * (c - b));
            (fa, fb, fc) = (fb, fc, F(c));
        }

        double left = Math.Min(a, c), right = Math.Max(a, c);
        double best = b, previous = b, older = b;
        double valueBest = fb, valuePrevious = fb, valueOlder = fb;
        double distance = 0, last = 0;
        for (int iteration = 0; iteration < 64; iteration++)
        {
            token.ThrowIfCancellationRequested();
            var middle = (left + right) * .5;
            var tolerance = .01 * Math.Abs(best) + 1e-10;
            if (Math.Max(best - left, right - best) <= 2 * tolerance) break;
            // A previous displacement below the search tolerance cannot support
            // another interpolation step. Reduce the bracket by the golden ratio.
            var proposed = Math.Abs(distance) > tolerance
                ? Vertex(previous, valuePrevious, best, valueBest, older, valueOlder)
                : double.NaN;
            if (proposed > left && proposed < right && Math.Abs(proposed - best) < .5 * Math.Abs(distance))
            {
                distance = last;
                last = Math.Min(proposed - left, right - proposed) < 2 * tolerance
                    ? Math.CopySign(tolerance, middle - best) : proposed - best;
            }
            else
            {
                distance = (best >= middle ? left : right) - best;
                last = fraction * distance;
            }
            var trial = best + Math.CopySign(Math.Max(tolerance, Math.Abs(last)), last);
            var value = F(trial);
            if (value <= valueBest)
            {
                if (trial >= best) left = best; else right = best;
                (older, previous, best) = (previous, best, trial);
                (valueOlder, valuePrevious, valueBest) = (valuePrevious, valueBest, value);
            }
            else
            {
                if (trial < best) left = trial; else right = trial;
                if (value <= valuePrevious || previous == best)
                {
                    (older, previous) = (previous, trial);
                    (valueOlder, valuePrevious) = (valuePrevious, value);
                }
                else if (value <= valueOlder || older == best || older == previous)
                    (older, valueOlder) = (trial, value);
            }
        }
        return Position(best);
    }

    private static double Vertex(double a, double fa, double b, double fb, double c, double fc)
    {
        var left = (b - a) * (fb - fc);
        var right = (b - c) * (fb - fa);
        return right == left ? double.NaN : b - .5 * ((b - c) * right - (b - a) * left) / (right - left);
    }
}
