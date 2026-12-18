using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.Interactions;

/// <summary>An ideal plane lens with air powers in mm^-1 and a beam-dependent phase.</summary>
public sealed class ParaxialLensInteractionModel : IInteractionModel
{
    public ParaxialLensInteractionModel(double powerX, double powerY, int opdMode = 1)
    {
        if (!double.IsFinite(powerX) || !double.IsFinite(powerY)) throw new ArgumentOutOfRangeException(nameof(powerX));
        if (powerX != powerY && opdMode != 1) throw new NotSupportedException("独立 X/Y 近轴光焦度使用光束积分 OPD 模式 1。");
        if (opdMode is not (0 or 1 or 2 or 3)) throw new NotSupportedException("近轴面支持模式 1/2，准直入射的模式 0，以及前焦面物点的模式 0/3。");
        PowerX = powerX; PowerY = powerY; OpdMode = opdMode;
    }

    public string Kind => "paraxial_lens";
    public double PowerX { get; }
    public double PowerY { get; }
    public int OpdMode { get; }

    /// <summary>Exact radial line integral of the direction-cosine change for an axial plane wave,
    /// referenced to the lens vertex. Shared by mode-2 ray phase and the corresponding coherent phase screen.</summary>
    public double AxialPlaneWavePhaseMillimeters(double x, double y, double refractiveIndexAfter)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(refractiveIndexAfter) || refractiveIndexAfter <= 0)
            throw new ArgumentOutOfRangeException(nameof(refractiveIndexAfter));
        var u = PowerX * x / refractiveIndexAfter; var v = PowerY * y / refractiveIndexAfter;
        var phase = -(PowerX * x * x + PowerY * y * y) / (1 + double.Hypot(1, double.Hypot(u, v)));
        return double.IsFinite(phase) ? phase : throw new ArithmeticException("Nonfinite plane-wave lens phase.");
    }

    internal Vector3D Outgoing(Vector3D incident, Vector3D position, double before, double after)
    {
        if (Math.Abs(incident.Z) < 1e-14 || before <= 0 || after <= 0)
            throw new ArithmeticException("近轴面需要非掠入射方向和正折射率。");
        var orientation = Math.CopySign(1, incident.Z);
        var d = new Vector3D((before * incident.X / incident.Z - orientation * PowerX * position.X) / after,
            (before * incident.Y / incident.Z - orientation * PowerY * position.Y) / after, 1);
        return Math.CopySign(1, incident.Z) * d / d.Length;
    }

    public RealRayInteractionResult Interact(RealRay ray, SurfaceInteractionContext context)
    {
        var geometry = InteractGeometry(RayState.FromRealRay(ray), context.RefractiveIndexBefore,
            context.RefractiveIndexAfter, context.Geometry, context.IsReflective);
        var phase = PowerX == 0 && PowerY == 0 && context.RefractiveIndexBefore == context.RefractiveIndexAfter ? 0
            : context.SurfacePhaseOpticalPath?.Invoke(ray, context)
                ?? throw new NotSupportedException("近轴面相位需要共享顺序追迹器提供物方光束及主光线，不能只用单个界面计算。");
        return new(ray with { Direction = geometry.Direction, OpticalPathDifference = ray.OpticalPathDifference + phase, IsNormalized = true },
            RayInteractionKind.Transmitted);
    }

    // The same direction and interface checks serve explicit geometry/power
    // traces. Their omitted scalar phase is zero, exactly as in the adapter.
    internal RayState InteractGeometry(RayState ray, double before, double after,
        OpticalSystemDesign.Core.Geometries.IGeometry? geometry, bool isReflective)
    {
        if (geometry is not OpticalSystemDesign.Core.Geometries.PlaneGeometry)
            throw new NotSupportedException("近轴作用必须位于平面上。");
        if (isReflective) throw new NotSupportedException("反射近轴面的相位和方向约定尚未验证。");
        return ray with
        {
            Direction = Outgoing(ray.Direction, ray.Origin, before, after),
            OpticalPathDifference = ray.OpticalPathDifference + 0d,
            IsNormalized = true
        };
    }

    public ParaxialRay Interact(ParaxialRay ray, SurfaceInteractionContext context) => ray with
    { Angle = (context.RefractiveIndexBefore * ray.Angle - PowerY * ray.Height) / context.RefractiveIndexAfter };

    public IInteractionModel Clone() => new ParaxialLensInteractionModel(PowerX, PowerY, OpdMode);
}
