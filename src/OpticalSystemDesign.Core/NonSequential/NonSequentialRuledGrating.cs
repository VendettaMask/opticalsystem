using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialDiffractionOrder(int Order, double Reflection, double Transmission);

/// <summary>Projected grooves parallel to local X; density is lines per micrometer.</summary>
public sealed class NonSequentialRuledGrating
{
    public double LinesPerMicrometer { get; }
    public int PrimaryOrder { get; }
    public bool SplitByTable { get; }
    public IReadOnlyList<NonSequentialDiffractionOrder> Orders { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EfficienciesIncludeInterfaceLoss { get; }

    internal static bool HasIncidentEfficiencies(NonSequentialDocument? document) => document?.Objects.Any(o =>
        o.Parameters.Grating is { EfficienciesIncludeInterfaceLoss: true }) == true;

    [JsonConstructor]
    public NonSequentialRuledGrating(double linesPerMicrometer, int primaryOrder, bool splitByTable = false,
        IReadOnlyList<NonSequentialDiffractionOrder>? orders = null, bool efficienciesIncludeInterfaceLoss = false)
    {
        if (!double.IsFinite(linesPerMicrometer) || Math.Abs(linesPerMicrometer) > 1e6 || Math.Abs((long)primaryOrder) > 1_000_000)
            throw new InvalidDataException("光栅频率或主级次无效。");
        var copy = orders?.ToArray() ?? [];
        if (copy.Length > 601 || copy.Any(o => o is null || o.Order is < -300 or > 300
            || !double.IsFinite(o.Reflection) || !double.IsFinite(o.Transmission)
            || o.Reflection is < 0 or > 1 || o.Transmission is < 0 or > 1)
            || copy.Select(o => o.Order).Distinct().Count() != copy.Length
            || copy.Sum(o => o.Reflection) > 1 + 1e-12 || copy.Sum(o => o.Transmission) > 1 + 1e-12)
            throw new InvalidDataException("衍射表需要唯一整数级次和非负能量份额，每条反射／透射通道的总份额不得超过 1。");
        LinesPerMicrometer = linesPerMicrometer; PrimaryOrder = primaryOrder; SplitByTable = splitByTable;
        Orders = Array.AsReadOnly(copy.OrderBy(o => o.Order).ToArray());
        EfficienciesIncludeInterfaceLoss = efficienciesIncludeInterfaceLoss;
    }

    internal void Validate(NonSequentialObjectDefinition item)
    {
        if (item.Parameters is not StandardLensParameters { Fresnel: null, Toroid: null } lens
            || lens.Behavior == NonSequentialSurfaceBehavior.Absorbing
            || item.Parameters.Waveplate is not null || item.Parameters.GaussianScattering is not null || item.SurfaceBsdf is not null)
            throw new NotSupportedException("直线光栅需要普通圆锥透镜基底，尚不支持同面的波片或散射组合。");
    }

    internal (Vector3D Direction, double Path) Diffract(Vector3D incident, Vector3D normal, double y,
        double wavelength, double n1, double n2, int order, bool reflected)
    {
        var gradient = order * LinesPerMicrometer * wavelength / 1000;
        var path = gradient * y;
        var result = ScalarSurfaceDiffraction.Interact(new RealRay(new(0, y, 0), incident, wavelength),
            new(normal, n1, n2, wavelength, reflected), reflected, path, 0, gradient).Ray;
        // Native geometric convention: a nonpropagating order follows the zero-order path.
        if (!double.IsFinite(result.Direction.Z))
        {
            result = ScalarSurfaceDiffraction.Interact(new RealRay(new(0, y, 0), incident, wavelength),
                new(normal, n1, n2, wavelength, reflected), reflected, 0, 0, 0).Ray;
            path = 0;
        }
        return (result.Direction, path);
    }
}
