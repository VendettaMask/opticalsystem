using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.Core.Tolerancing;

public readonly record struct SensitivitySample(double Delta, double Criterion, double Fitted);

/// <summary>Coefficients in ascending powers of the operand's physical perturbation, including the constant.</summary>
public sealed record SensitivityPolynomial(int Terms, double Minimum, double Maximum,
    IReadOnlyList<double> Coefficients, double? RmsResidual, IReadOnlyList<SensitivitySample> Samples)
{
    // Both single and joint studies supply already compensated endpoints. Only interior
    // samples incur new evaluations. The callback uses the same scaling as inverse tolerancing.
    public static SensitivityPolynomial? Fit(int terms, double minimum, double maximum,
        double lower, double upper, Func<bool, double, double> evaluate)
    {
        if (terms == 0) return null;
        if (terms is not (3 or 5)) throw new ArgumentOutOfRangeException(nameof(terms));
        SensitivityPolynomial Unavailable() => new(terms, minimum, maximum, [], null, []);
        double span = maximum - minimum;
        if (!(span > 0) || !double.IsFinite(span) || !double.IsFinite(lower) || !double.IsFinite(upper))
            return Unavailable();

        var x = new double[terms + 1];
        var y = new double[terms + 1];
        var matrix = new double[terms + 1, terms];
        for (var i = 0; i <= terms; i++)
        {
            double fraction = (double)i / terms;
            x[i] = i == terms ? maximum : minimum + span * fraction;
            if (i > 0 && x[i] <= x[i - 1]) return Unavailable();
            if (i == 0) y[i] = lower;
            else if (i == terms) y[i] = upper;
            else
            {
                // Same-sign ranges use their farther endpoint, including negative-only ranges.
                bool positive = x[i] >= 0;
                double scale = x[i] == 0 ? 0 : x[i] / (positive ? maximum : minimum);
                y[i] = evaluate(positive, scale);
                if (!double.IsFinite(y[i])) return Unavailable();
            }
            double u = 2 * fraction - 1;
            matrix[i, 0] = 1;
            for (var j = 1; j < terms; j++) matrix[i, j] = u * matrix[i, j - 1];
        }

        // Fit on [-1,1] so very small tolerances do not make the Vandermonde columns singular.
        // Remove a constant offset before QR to retain small changes on a large baseline.
        var normalized = QrLeastSquares.Solve(matrix, y.Select(value => value - lower).ToArray(), requireFullRank: true);
        normalized[0] += lower;
        var samples = new SensitivitySample[terms + 1];
        double squared = 0;
        for (var i = 0; i <= terms; i++)
        {
            double fit = 0;
            for (var j = 0; j < terms; j++) fit += normalized[j] * matrix[i, j];
            samples[i] = new(x[i], y[i], fit);
            squared += (fit - y[i]) * (fit - y[i]);
        }

        // Compose the fitted polynomial with u = slope * delta + offset for the report.
        var coefficients = new double[terms];
        double slope = 2 / span, offset = -1 - minimum * slope;
        for (var j = terms - 1; j >= 0; j--)
        {
            for (var k = terms - 1 - j; k > 0; k--)
                coefficients[k] = offset * coefficients[k] + slope * coefficients[k - 1];
            coefficients[0] = offset * coefficients[0] + normalized[j];
        }
        if (!double.IsFinite(squared) || !coefficients.All(double.IsFinite)) return Unavailable();
        return new(terms, minimum, maximum, coefficients, Math.Sqrt(squared / samples.Length), samples);
    }
}
