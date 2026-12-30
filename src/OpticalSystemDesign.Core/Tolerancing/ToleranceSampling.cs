namespace OpticalSystemDesign.Core.Tolerancing;

/// <summary>Sampling law for one bounded manufacturing error. Endpoints are independent of the law.</summary>
public readonly record struct ToleranceSampling
{
    private readonly int _sigmaSpan;
    private readonly bool _parabolic;
    private readonly UserDefinedDistribution? _table;

    public static ToleranceSampling Uniform => default;
    public static ToleranceSampling Parabolic => new(0, true);
    public static ToleranceSampling UserDefined(UserDefinedDistribution table) =>
        new(table ?? throw new ArgumentNullException(nameof(table)));
    private ToleranceSampling(UserDefinedDistribution table) => _table = table;
    public static ToleranceSampling Normal(int sigmaSpan = 2) => sigmaSpan is >= 1 and <= 10
        ? new(sigmaSpan, false) : throw new ArgumentOutOfRangeException(nameof(sigmaSpan));

    private ToleranceSampling(int sigmaSpan, bool parabolic) => (_sigmaSpan, _parabolic) = (sigmaSpan, parabolic);

    public static double DrawNormal(Random random, double minimum, double maximum, double standardDeviations)
    {
        if (!double.IsFinite(standardDeviations) || standardDeviations is < .01 or > 100)
            throw new ArgumentOutOfRangeException(nameof(standardDeviations));
        return VariableRangePerturbation.SampleDelta(random, minimum, maximum, true, standardDeviations);
    }

    public double Draw(Random random, double minimum, double maximum)
    {
        if (_table is not null) return double.Lerp(minimum, maximum, _table.Quantile(random.NextDouble()));
        // On [-1,1] the parabolic CDF is (1 + x³)/2.
        if (_parabolic)
            return minimum + (maximum - minimum) * (0.5 + 0.5 * Math.Cbrt(2 * random.NextDouble() - 1));
        return VariableRangePerturbation.SampleDelta(random, minimum, maximum, _sigmaSpan > 0, _sigmaSpan);
    }
}
