using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Scattering;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NonSequentialImportanceTarget(Guid ObjectId, double Radius, double LimitSteradians);

public sealed class NonSequentialImportanceSampling
{
    public bool Enabled { get; }
    public IReadOnlyList<NonSequentialImportanceTarget> Targets { get; }
    public NonSequentialImportanceSampling(bool enabled, IReadOnlyList<NonSequentialImportanceTarget> targets)
    {
        if (targets is null || targets.Count is < 1 or > 6 || targets.Any(t => t is null || t.ObjectId == Guid.Empty
            || !(t.Radius > 0) || !double.IsFinite(t.Radius) || !(t.LimitSteradians > 0) || !double.IsFinite(t.LimitSteradians)))
            throw new InvalidDataException("重要性采样需要 1 至 6 个有效目标、正半径和立体角上限。");
        Enabled = enabled;
        Targets = Array.AsReadOnly(targets.ToArray());
    }

    internal void Validate(NonSequentialObjectDefinition owner, IReadOnlyDictionary<Guid, NonSequentialObjectDefinition> objects)
    {
        if (Targets.Any(t => t.ObjectId == owner.Id || !objects.ContainsKey(t.ObjectId)))
            throw new InvalidDataException("重要性采样目标缺失或指向散射面自身。");
        if (NonSequentialDocumentTracer.Behavior(owner) != NonSequentialSurfaceBehavior.Reflective)
            throw new NotSupportedException("当前目标球采样需要反射面。");
        var count = owner.SurfaceBsdf?.MirrorScatterRays ?? owner.Parameters.LambertianSettings?.Face(1)?.ScatterRayCount;
        if (!count.HasValue || count < 1 || Enabled && (count != Targets.Count ||
            owner.SurfaceBsdf is null && owner.Parameters.LambertianSettings?.Face(1)?.Fraction != 1))
            throw new NotSupportedException("目标球采样需要逐面朗伯或表格反射模型，启用时散射线数须与目标数相同。");
    }
}

public sealed partial class NonSequentialDocumentTracer
{
    private readonly record struct TargetCone(Vector3D Axis, double Height, double ProjectedAngle);

    // Uniform solid-angle samples with a balance denominator across all proposals.
    // Repeated targets split the estimate instead of counting their energy twice.
    private static SurfaceScatterPathSet? TargetedReflections(NonSequentialDocument document,
        NonSequentialImportanceSampling settings, Vector3D point, Vector3D normal, IBsdf? model,
        BsdfContext? context, double reflection, double survival, Random random)
    {
        Span<TargetCone> cones = stackalloc TargetCone[settings.Targets.Count];
        for (int i = 0; i < cones.Length; i++)
        {
            var target = settings.Targets[i];
            var delta = document.ToWorldPoint(target.ObjectId, default) - point;
            var distance = delta.Length;
            if (distance <= target.Radius) return null;
            var sine = target.Radius / distance;
            var height = sine * sine / (1 + Math.Sqrt(1 - sine * sine));
            var omega = 2 * Math.PI * height;
            if (omega > target.LimitSteradians || !(omega > 0)) return null;
            // Cone support and the projected solid angle of the target disk
            // are distinct. The latter is pi sin²(atan(radius / distance)).
            var projected = Math.PI * sine * sine / (1 + sine * sine);
            cones[i] = new(delta / distance, height, projected);
        }

        var rays = new List<SurfaceScatterPath>(cones.Length);
        double sum = 0;
        foreach (var cone in cones)
        {
            var t = BsdfContext.Cross(Math.Abs(cone.Axis.Z) < .9 ? new(0, 0, 1) : new Vector3D(0, 1, 0), cone.Axis);
            t = Normalize(t);
            var h = random.NextDouble() * cone.Height;
            var (s, c) = Math.SinCos(2 * Math.PI * random.NextDouble());
            var direction = Normalize(cone.Axis * (1 - h) + (t * c + BsdfContext.Cross(cone.Axis, t) * s) * Math.Sqrt(h * (2 - h)));
            var cosine = Dot(normal, direction);
            if (cosine <= 0) continue;
            double density = 0;
            foreach (var other in cones)
                if (other.Equals(cone) || Dot(other.Axis, direction) >= 1 - other.Height)
                    density += 1 / other.ProjectedAngle;
            var brdf = model switch
            {
                null => 1 / Math.PI,
                MeasuredBsdf { Data.Grid: ZemaxBsdfDistribution grid } => grid.TargetReflection(context!, direction),
                _ => throw new NotSupportedException("当前目标球采样不支持此类散射分布。")
            };
            var weight = reflection * brdf * cosine / density;
            if (weight > 0) rays.Add(new(direction, weight, true, true));
            sum += weight;
        }
        var power = reflection * survival;
        if (!double.IsFinite(sum) || sum > power)
            throw new InvalidDataException("目标球散射权重超过可用能量，请缩小目标球或降低立体角上限。");
        return new(rays, power - sum);
    }
}
