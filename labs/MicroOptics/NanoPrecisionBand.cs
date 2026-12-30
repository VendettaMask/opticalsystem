namespace OpticalSystemDesign.MicroOptics;

// A local solve, not interpolation of the whole-nm overview. Use integer pm
// for the grid so the end point and all three solves share the same wavelength.
public sealed record NanoPrecisionBand(double FirstNm, double LastNm, double StepNm = .25, int HighestOrder = 9)
{
    public bool CircularNormals { get; init; }
    public static bool SupportsCircularNormals(NanoScene scene) =>
        scene.Structures is [{ Shape: NanoShape.Cylinder } c] && 2 * c.Radius < Math.Min(c.PitchX, c.PitchY);

    private static int Pm(double nm) => (int)Math.Round(nm * 1000);
    internal int Count => (Pm(LastNm) - Pm(FirstNm)) / Pm(StepNm) + 1;
    internal double At(int i) => (Pm(FirstNm) + i * Pm(StepNm)) / 1000d;
    internal int[] Orders => HighestOrder < 7
        ? [HighestOrder - 2, HighestOrder - 1, HighestOrder]
        : [HighestOrder - 4, HighestOrder - 2, HighestOrder];

    internal void Validate()
    {
        static bool Aligned(double value) => Math.Abs(value * 1000 - Pm(value)) < 1e-7;
        if (!(FirstNm >= NanoSpectrumSolver.FirstNm && LastNm <= NanoSpectrumSolver.LastNm &&
            FirstNm <= LastNm && StepNm is >= .001 and <= 1 &&
            Aligned(FirstNm) && Aligned(LastNm) && Aligned(StepNm)) ||
            (Pm(LastNm) - Pm(FirstNm)) % Pm(StepNm) != 0 || Count > 25)
            throw new InvalidDataException("核验波段须在 450–750 nm 内，步长 0.001–1 nm，最多三位小数，等距包含两端且不超过 25 点。");
        if (HighestOrder is < 3 or > 25)
            throw new InvalidDataException("核验最高阶数须为 3 到 25 的整数。");
    }

    internal void CheckBasis(NanoUnitCell cell, int order, (bool X, bool Y) mirrors)
    {
        if (CircularNormals && !SupportsCircularNormals(cell.Scene))
            throw new InvalidDataException("圆柱法向分解需要单根圆柱，直径须小于两个周期。");
        bool patterned2D = !cell.UniformX && !cell.UniformY;
        bool symmetric = mirrors.X || mirrors.Y;
        bool single = Count == 1 && symmetric;
        int limit = !patterned2D || single ? 25 : symmetric ? 19 : 9;
        if (order < 1 || order > limit)
            throw new InvalidDataException("二维核验最高 9 阶。具有入射镜面对称性时，多点最高 19 阶，单点最高 25 阶。");
        // SolveAll uses the full 2*n basis. Reserve the larger workload for
        // one wavelength. Keep the existing limits for multi-point scans.
        if (!patterned2D) return;
        int waves = (2 * order + 1) * (2 * order + 1);
        int dimension = 2 * waves;
        long budget = single ? 2L * 5202 * 5202 * 5202 : symmetric ? 64_000_000_000L : 8_000_000_000L;
        if (symmetric && cell.Scene.RcwaOptions.NeedsControl) budget /= single ? 2 : 4;
        // Each interface retains four scattering and two LU/Schur blocks.
        long blockBytes = 16L * dimension * dimension;
        long storage = blockBytes * (8L * cell.Interfaces.Length + 12);
        if ((long)waves * waves * cell.Objects.Length > 8_000_000 ||
            storage > GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 2 ||
            (long)dimension * dimension * dimension * Count * (cell.Interfaces.Length - 1) > budget)
            throw new InvalidDataException("多阶核验超出计算上限，请减少波长点数、层数或最高阶数。");
    }

    internal NanoSpectrumSample[] Scan(NanoUnitCell cell, IProgress<NanoProgress>? progress, CancellationToken token)
    {
        var orders = Orders;
        var solvers = new NanoRcwa[3];
        for (int i = 2; i >= 0; i--)
        {
            token.ThrowIfCancellationRequested();
            solvers[i] = NanoRcwa.PrecisionBasis(cell, orders[i]);
        }
        // A resonance can appear steady within one product rule while its
        // position still differs under another. Compare matched truncations.
        var direct = cell.Scene.RcwaOptions.NeedsControl ? NanoRcwa.PrecisionBasis(new NanoUnitCell(
            cell.Scene with
            {
                Precision = this with { CircularNormals = false },
                S4 = cell.Scene.RcwaOptions.Circular ? new(Circular: true) : null
            }), HighestOrder) : null;
        int runs = direct == null ? 3 : 4;
        var samples = new NanoSpectrumSample[Count];
        for (int j = 0; j < samples.Length; j++)
        {
            try { samples[j] = Evaluate(j, At(j)); }
            catch (NanoRcwa.GrazingOrderException)
            {
                samples[j] = NanoRcwa.GrazingOrderException.Missing(At(j));
                progress?.Report(new(runs * (j + 1), runs * samples.Length));
                token.ThrowIfCancellationRequested();
            }
        }
        return samples;

        NanoSpectrumSample Evaluate(int j, double nm)
        {
            var values = new NanoSpectrumSample[3];
            var powers = new DiffractionPower[3][][];
            for (int k = 0; k < solvers.Length; k++)
            {
                token.ThrowIfCancellationRequested();
                powers[k] = solvers[k].Orders(nm, token);
                values[k] = NanoRcwa.SampleFromOrders(cell.Scene, nm, powers[k], retainFailedPower: true);
                progress?.Report(new(runs * j + k + 1, runs * samples.Length) { Wavelength = nm, FourierOrder = orders[k] });
            }
            token.ThrowIfCancellationRequested();
            // Require every pair, including the two outer truncations.
            // Keep the measured differences even if the individual power check failed.
            static double Difference(DiffractionPower[] a, DiffractionPower[] b) =>
                NanoFdtd.OrderChange(a, b, requirePassive: false);
            double Bound(int pol) => Math.Max(Difference(powers[0][pol], powers[1][pol]),
                Math.Max(Difference(powers[1][pol], powers[2][pol]), Difference(powers[0][pol], powers[2][pol])));
            var review = new NanoOrderReview(orders[0], orders[1], orders[2], values[0], values[1], values[2], Bound(0), Bound(1));
            if (direct != null)
            {
                var control = direct.Orders(nm, token);
                review = review with
                {
                    Direct = NanoRcwa.SampleFromOrders(cell.Scene, nm, control, retainFailedPower: true),
                    DirectPowerChange = Math.Max(Difference(powers[2][0], control[0]), Difference(powers[2][1], control[1]))
                };
                progress?.Report(new(runs * (j + 1), runs * samples.Length) { Wavelength = nm, FourierOrder = HighestOrder });
                token.ThrowIfCancellationRequested();
            }
            return values[2] with { OrderReview = review, Resolved = review.Consistent };
        }
    }
}

public sealed record NanoOrderReview(int LowOrder, int MiddleOrder, int HighOrder,
    NanoSpectrumSample Low, NanoSpectrumSample Middle, NanoSpectrumSample High, double PPowerChange, double SPowerChange)
{
    [System.Text.Json.Serialization.JsonInclude]
    public NanoSpectrumSample? Direct { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public double? DirectPowerChange { get; internal init; }
    public double MaximumPowerChange => Math.Max(PPowerChange, SPowerChange);
    public bool OrdersStable => MaximumPowerChange <= .01;
    public bool PowerValid => Low.Resolved && Middle.Resolved && High.Resolved && Direct?.Resolved != false;
    public bool Consistent => PowerValid && OrdersStable && (Direct == null || DirectPowerChange <= .01);
    internal NanoOrderReview WithDetectors(NanoScene scene) => this with
    {
        Low = Low.WithDetectors(scene),
        Middle = Middle.WithDetectors(scene),
        High = High.WithDetectors(scene),
        Direct = Direct?.WithDetectors(scene)
    };
}
