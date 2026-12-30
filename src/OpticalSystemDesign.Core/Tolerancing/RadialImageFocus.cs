using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Tolerancing;

/// <summary>
/// Axial focus of a planar detector. Relative ray coordinates are affine in
/// the last gap. Their lengths are nonlinear, even when the sum of squares is quadratic.
/// </summary>
internal static class RadialImageFocus
{
    internal static bool TryOptimize(OptimizationProblem problem, double nominalShift, int cycles, CancellationToken token, bool orthogonalOnly = false)
    {
        if (problem.Variables.Count != 1 || problem.Operands.Count < 2 || problem.Operands.Count % 2 != 0)
            return false;
        for (var i = 0; i < problem.Operands.Count; i += 2)
        {
            var x = problem.Operands[i];
            var y = problem.Operands[i + 1];
            if ((x.Name, y.Name) is not (("TRCX", "TRCY") or ("TRAX", "TRAY"))
                || x.Weight <= 0 || x.Weight != y.Weight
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

        // OD alone minimizes the one-dimensional squared norm exactly. For DLS
        // the preliminary line search is followed by radial residual updates.
        var current = orthogonalOnly ? Bound(origin - linear / quadratic)
            : Search(Merit, origin, variable.LowerBound, variable.UpperBound, token);
        for (int cycle = 0; !orthogonalOnly && cycle < cycles; cycle++)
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

    // Fit the squared OPD about the chief-ray reference sphere, retaining
    // the linear phase ramp. Piston is removed separately for each wavelength.
    internal static bool TryWavefrontFocus(OptimizationProblem phase, CancellationToken token)
    {
        var variable = phase.Variables.Single();
        var center = Math.Clamp(variable.Value, variable.LowerBound, variable.UpperBound);
        if (!(center > 0)) return false;
        var step = Math.Min(.1, center * .01);
        step = Math.Min(step, (variable.UpperBound - variable.LowerBound) / 4);
        if (!(step > 1e-10)) return false;
        center = Math.Clamp(center, variable.LowerBound + step, variable.UpperBound - step);

        double Cost(double gap)
        {
            token.ThrowIfCancellationRequested();
            return phase.EvaluateAtScaled([variable.Scaler.ToScaled(gap)]).Merit;
        }
        try
        {
            // The chief sphere changes with the image position. A single fit
            // about the mechanical spacing can be biased for a large defocus.
            double vertex = center;
            for (var iteration = 0; iteration < 4; iteration++, step *= .5)
            {
                center = Math.Clamp(vertex, variable.LowerBound + step, variable.UpperBound - step);
                var mid = Cost(center);
                var low = Cost(center - step);
                var high = Cost(center + step);
                var curvature = high + low - 2 * mid;
                if (!(curvature > 0)) return false;
                vertex = center - .5 * step * (high - low) / curvature;
                if (!double.IsFinite(vertex)) return false;
                if (Math.Abs(vertex - center) < 1e-6) break;
            }
            variable.Value = Math.Clamp(vertex, variable.LowerBound, variable.UpperBound);
            return true;
        }
        catch (OptimizationEvaluationException)
        {
            // A vignetted pilot ray can invalidate the OPD fit. The transfer
            // search can still evaluate the actual pupil from the nominal gap.
            return false;
        }
    }

    // The MTF objective can have several distinct peaks in focus. Use the same
    // OD bracket as the radial merit, evaluating the actual transfer at every
    // position. Its DLS residuals are the weighted field errors from unity.
    internal static bool TryOptimizeTransfer(OptimizationProblem problem, double nominalShift, int cycles,
        CancellationToken token, bool orthogonalOnly)
    {
        var variable = problem.Variables.Single();
        double Bound(double x) => Math.Clamp(x, variable.LowerBound, variable.UpperBound);
        var origin = Bound(variable.Value + nominalShift);
        if (!(origin > 1e-8) || !double.IsFinite(origin)) return false;
        var values = new Dictionary<double, OptimizationEvaluation>();
        OptimizationEvaluation At(double gap)
        {
            token.ThrowIfCancellationRequested();
            if (values.TryGetValue(gap, out var prior)) return prior;
            var evaluation = problem.EvaluateAtScaled([variable.Scaler.ToScaled(gap)]);
            values.Add(gap, evaluation);
            return evaluation;
        }
        double Merit(double gap) => Math.Sqrt(At(gap).Merit);
        // Keep the physical variable inside its declared range. Outside the
        // feasible interval the thickness constraint adds a quadratic cost
        // (weight 100, lengths in mm) to the field residuals. Clipping the
        // whole objective instead would turn the search into a flat plateau.
        var totalWeight = problem.Operands.Sum(row => Math.Abs(row.Weight));
        if (!(totalWeight > 0)) return false;
        var current = origin;
        for (int i = 0; i < (orthogonalOnly ? cycles : 1); i++)
        {
            var candidate = Search(Merit, current, variable.LowerBound, variable.UpperBound, token,
                orthogonalOnly ? 1e-4 : .01, 100 / totalWeight);
            if (!(Merit(candidate) < Merit(current))) break;
            current = candidate;
        }
        for (int i = 0; !orthogonalOnly && i < cycles; i++)
        {
            var before = Merit(current);
            var step = Math.Max(Math.Abs(current) * 1e-6, 1e-10);
            if (current + step > variable.UpperBound) step = -step;
            step = Difference(step, before, Merit(Bound(current + step)));
            step = Bound(current + step) - current;
            if (step == 0) break;
            var residual = At(current).ObjectiveResiduals;
            var next = At(current + step).ObjectiveResiduals;
            double gradient = 0, normal = 0;
            for (int j = 0; j < residual.Length; j++)
            {
                var derivative = (next[j] - residual[j]) / step;
                gradient += derivative * residual[j];
                normal += derivative * derivative;
            }
            if (!(normal > 0) || !double.IsFinite(gradient / normal)) break;
            var candidate = DampedStep(current, gradient / normal, before, Merit, Bound, token);
            if (candidate == current) break;
            current = candidate;
        }
        problem.SetScaledVariableVector([variable.Scaler.ToScaled(current)]);
        return true;
    }

    // For an uphill trial, decrease the finite difference in proportion to
    // the square root of the measured fractional loss and reverse its sign.
    // This keeps the derivative local even at a narrow MTF peak.
    private static double Difference(double step, double before, double trial)
    {
        if (!(before > 0) || trial <= before * (1 + 1e-7)) return step;
        var increase = (trial - before) / before;
        return -step * Math.Sqrt(Math.Pow(10, -8.5) / increase);
    }

    // A rejected DLS update is retried at a tenth of its displacement.
    // If neither update improves the merit, increase damping and solve again.
    private static double DampedStep(double current, double correction, double before,
        Func<double, double> merit, Func<double, double> bound, CancellationToken token)
    {
        for (double damping = .005; damping <= 5e7; damping *= 10)
        {
            token.ThrowIfCancellationRequested();
            var move = correction / (1 + damping);
            var trial = bound(current - move);
            if (trial == current) break;
            if (merit(trial) < before) return trial;
            trial = bound(current - .1 * move);
            if (trial == current) break;
            if (merit(trial) < before) return trial;
        }
        return current;
    }

    // Bracket in units of one percent of the initial spacing. The relative stopping
    // test is on displacement, not the much larger absolute image distance.
    internal static double Search(Func<double, double> merit, double origin, double minimum, double maximum,
        CancellationToken token, double relativeTolerance = .01, double constraintWeight = 0)
    {
        const double golden = 1.618034, fraction = .381966;
        double step = origin * .01;
        double Position(double t) => Math.Clamp(origin + step * t, minimum, maximum);
        double F(double t)
        {
            var position = Position(t);
            var value = merit(position);
            var violation = origin + step * t - position;
            return constraintWeight == 0 || violation == 0 ? value
                : Math.Sqrt(value * value + constraintWeight * violation * violation);
        }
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
            var tolerance = relativeTolerance * Math.Abs(best) + 1e-10;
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
