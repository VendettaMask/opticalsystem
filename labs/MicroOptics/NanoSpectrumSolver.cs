namespace OpticalSystemDesign.MicroOptics;

public enum NanoSolver { Rcwa, Fdtd }

// Only present in the spectral interval of a Rayleigh threshold. The actual
// time-domain result stays available even when it fails its pulse checks.
public sealed record NanoCutoffReview(NanoSpectrumSample Pulse);

// These are two independently propagated pulses, before any cutoff treatment.
// The bound includes both polarizations and any subset of propagating orders.
public sealed record NanoMeshReview(double CoarseStepNm, double FineStepNm, NanoSpectrumSample Coarse,
    NanoSpectrumSample Fine, double MaximumPowerChange, bool NearCutoff)
{
    // Keep the individual order bounds. An unpolarized average can hide
    // opposite changes in p and s, especially at a narrow resonance.
    [System.Text.Json.Serialization.JsonInclude]
    public double? PPowerChange { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public double? SPowerChange { get; internal init; }
    public bool TimeStable => Coarse.Resolved && Fine.Resolved;
    public bool Consistent => !NearCutoff && TimeStable && MaximumPowerChange <= .01;
}

public sealed record NanoPolarizedFlux(double PT, double PR, double ST, double SR)
{
    // At normal incidence the existing XY symmetry reduction can use
    // a single power pass. Local vector fields still require their own run.
    [System.Text.Json.Serialization.JsonInclude]
    public bool SharedBySymmetry { get; internal init; }
}

[Flags]
public enum NanoTimeIssue
{
    None = 0, NegativePower = 1, OrderDrift = 2, FieldDrift = 4, ExcessPower = 8,
    IncidentMismatch = 16, InsufficientWindows = 32
}

// The requested record is preserved even when the fields need more time to
// settle. Duration is the total integration time, including the flight allowance.
public sealed record NanoBlochWindow(int Steps, double DurationFs, double InitialT, double InitialR,
    double FieldChange, double PowerChange, bool Stable)
{
    // Full finite-time plane flux before projecting onto propagating orders.
    [System.Text.Json.Serialization.JsonInclude]
    public double MonitorT { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public double MonitorR { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public double IncidentMismatch { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public NanoTimeIssue Issues { get; internal init; }
}
public sealed record NanoBlochReview(int RequestedSteps, NanoBlochWindow P, NanoBlochWindow S);

public sealed record NanoSpectrumSample(double Wavelength, double Transmission, double Reflection, double PowerBalance,
    bool Resolved = true)
{
    [System.Text.Json.Serialization.JsonInclude]
    public IReadOnlyList<NanoDiffractionOrder> Orders { get; private init; } = [];
    [System.Text.Json.Serialization.JsonInclude]
    public NanoCutoffReview? Cutoff { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public NanoMeshReview? MeshReview { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public NanoOrderReview? OrderReview { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public bool RcwaCutoffUnresolved { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public bool RcwaPowerInvalid { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public NanoPolarizedFlux? Polarized { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public NanoFieldSlice? Field { get; internal init; }
    [System.Text.Json.Serialization.JsonInclude]
    public NanoBlochReview? BlochReview { get; internal init; }
    // Return the time-domain reading before cutoff and mesh rejection.
    public NanoSpectrumSample OriginalSample() => Cutoff?.Pulse ?? MeshReview?.Fine ?? this;
    public double DetectedTransmission => Orders.Where(o => o.InTransmissionCone).Sum(o => o.Transmission);
    public double DetectedReflection => Orders.Where(o => o.InReflectionCone).Sum(o => o.Reflection);

    public NanoSpectrumSample WithDetectors(NanoScene scene) => WithOrders(scene, Orders) with
    {
        OrderReview = OrderReview?.WithDetectors(scene),
        Cutoff = Cutoff is { } check ? check with { Pulse = check.Pulse.WithDetectors(scene) } : null,
        MeshReview = MeshReview is { } mesh ? mesh with
        {
            Fine = mesh.Fine.WithDetectors(scene),
            Coarse = mesh.Coarse.WithDetectors(scene)
        } : null
    };

    internal NanoSpectrumSample WithOrders(NanoScene scene, IEnumerable<NanoDiffractionOrder> orders) =>
        this with { Orders = Array.AsReadOnly(orders.Select(o => o.WithDetectors(scene)).ToArray()) };

    public bool Equals(NanoSpectrumSample? other) => other != null && Wavelength == other.Wavelength &&
        Transmission.Equals(other.Transmission) && Reflection.Equals(other.Reflection) &&
        PowerBalance.Equals(other.PowerBalance) && Resolved == other.Resolved && Cutoff == other.Cutoff &&
        MeshReview == other.MeshReview && Polarized == other.Polarized && BlochReview == other.BlochReview &&
        Field == other.Field && OrderReview == other.OrderReview && RcwaCutoffUnresolved == other.RcwaCutoffUnresolved &&
        RcwaPowerInvalid == other.RcwaPowerInvalid && Orders.SequenceEqual(other.Orders);
    public override int GetHashCode() => HashCode.Combine(Wavelength, Transmission, Reflection, PowerBalance,
        Resolved, Cutoff, MeshReview, HashCode.Combine(Polarized, BlochReview, OrderReview, RcwaCutoffUnresolved, RcwaPowerInvalid));
}

public readonly record struct NanoProgress(int Completed, int Total)
{
    public double? Wavelength { get; init; }
    public int? FourierOrder { get; init; }
    public bool IsS { get; init; }
    public double ElapsedFs { get; init; }
}

public static class NanoSpectrumSolver
{
    public const int FirstNm = 450, LastNm = 750, Count = LastNm - FirstNm + 1;
    public const int DefaultOrder = 3;

    public static NanoSpectrumSample[] Calculate(NanoScene scene, CancellationToken cancellation = default) =>
        Calculate(scene, scene.Solver, scene.FourierOrder, cancellation: cancellation);

    public static NanoMeshPlan PlanMesh(NanoScene scene)
    {
        if (scene.Finite != null) return NanoFiniteSolver.Plan(scene).Mesh;
        var cell = new NanoUnitCell(scene);
        var grid = NanoFdtd.Plan(cell);
        NanoFdtd.CheckMonitor(cell, grid);
        return grid.Mesh;
    }

    internal static NanoSpectrumSample Combine(NanoScene scene, double nm, DiffractionPower[][] powers, bool resolved)
    {
        var orders = powers[0].Zip(powers[1], (a, b) => new NanoDiffractionOrder(a.M, a.N, a.Direction,
            .5 * (a.Transmission + b.Transmission), .5 * (a.Reflection + b.Reflection), false, false)).ToArray();
        double t = orders.Sum(o => o.Transmission), r = orders.Sum(o => o.Reflection);
        return new NanoSpectrumSample(nm, t, r, 1 - t - r, resolved)
        {
            Polarized = new(powers[0].Sum(o => o.Transmission), powers[0].Sum(o => o.Reflection),
                powers[1].Sum(o => o.Transmission), powers[1].Sum(o => o.Reflection))
        }.WithOrders(scene, orders);
    }

    public static NanoSpectrumSample[] Calculate(NanoScene scene, NanoSolver solver, int? order = null,
        IProgress<NanoProgress>? progress = null, CancellationToken cancellation = default,
        IProgress<NanoFieldSlice>? live = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var cell = new NanoUnitCell(scene);
        return solver switch
        {
            NanoSolver.Rcwa when scene.Precision is { } band => band.Scan(cell, progress, cancellation),
            NanoSolver.Rcwa => new NanoRcwa(cell, order ?? scene.FourierOrder).Scan(progress, cancellation),
            NanoSolver.Fdtd => NanoFdtd.Scan(cell, progress, cancellation, live),
            _ => throw new ArgumentOutOfRangeException(nameof(solver))
        };
    }
}
