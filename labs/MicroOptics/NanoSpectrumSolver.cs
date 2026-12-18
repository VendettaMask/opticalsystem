namespace OpticalSystemDesign.MicroOptics;

public enum NanoSolver { Rcwa, Fdtd }

public sealed record NanoSpectrumSample(int Wavelength, double Transmission, double Reflection, double PowerBalance,
    bool Resolved = true)
{
    public IReadOnlyList<NanoDiffractionOrder> Orders { get; private init; } = [];
    public double DetectedTransmission => Orders.Where(o => o.InTransmissionCone).Sum(o => o.Transmission);
    public double DetectedReflection => Orders.Where(o => o.InReflectionCone).Sum(o => o.Reflection);

    public NanoSpectrumSample WithDetectors(NanoScene scene) => WithOrders(scene, Orders);

    internal NanoSpectrumSample WithOrders(NanoScene scene, IEnumerable<NanoDiffractionOrder> orders) =>
        this with { Orders = Array.AsReadOnly(orders.Select(o => o.WithDetectors(scene)).ToArray()) };

    public bool Equals(NanoSpectrumSample? other) => other != null && Wavelength == other.Wavelength &&
        Transmission.Equals(other.Transmission) && Reflection.Equals(other.Reflection) &&
        PowerBalance.Equals(other.PowerBalance) && Resolved == other.Resolved && Orders.SequenceEqual(other.Orders);
    public override int GetHashCode() => HashCode.Combine(Wavelength, Transmission, Reflection, PowerBalance, Resolved);
}

public readonly record struct NanoProgress(int Completed, int Total);

public static class NanoSpectrumSolver
{
    public const int FirstNm = 450, LastNm = 750, Count = LastNm - FirstNm + 1;
    public const int DefaultOrder = 3;

    public static NanoSpectrumSample[] Calculate(NanoScene scene, CancellationToken cancellation = default) =>
        Calculate(scene, scene.Solver, scene.FourierOrder, cancellation: cancellation);

    public static NanoMeshPlan PlanMesh(NanoScene scene) => NanoFdtd.Plan(new NanoUnitCell(scene)).Mesh;

    public static NanoSpectrumSample[] Calculate(NanoScene scene, NanoSolver solver, int? order = null,
        IProgress<NanoProgress>? progress = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var cell = new NanoUnitCell(scene);
        return solver switch
        {
            NanoSolver.Rcwa => new NanoRcwa(cell, order ?? scene.FourierOrder).Scan(progress, cancellation),
            NanoSolver.Fdtd => NanoFdtd.Scan(cell, progress, cancellation),
            _ => throw new ArgumentOutOfRangeException(nameof(solver))
        };
    }
}
