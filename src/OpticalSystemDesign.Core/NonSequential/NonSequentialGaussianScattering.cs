using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

public enum NonSequentialGaussianModel { Isotropic, PlaneOfIncidence }

/// <summary>Gaussian widths in projected direction cosines (not degrees or radians).</summary>
public sealed record NonSequentialGaussianFace(int FaceNumber, double Fraction, double SigmaP, double SigmaQ,
    int ScatterRayCount = 1, double Survival = 1, NonSequentialGaussianModel Model = NonSequentialGaussianModel.Isotropic,
    double UnusedParameter4 = 0, double UnusedParameter5 = 0, double UnusedParameter6 = 0);

public sealed class NonSequentialGaussianScattering
{
    public IReadOnlyList<NonSequentialGaussianFace> Faces { get; }

    [JsonConstructor]
    public NonSequentialGaussianScattering(IReadOnlyList<NonSequentialGaussianFace> faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        if (faces.Count is < 1 or > 1024 || faces.Any(f => f is null || f.FaceNumber <= 0
            || !Enum.IsDefined(f.Model) || !double.IsFinite(f.Fraction) || f.Fraction is < 0 or > 1
            || !double.IsFinite(f.SigmaP) || f.SigmaP is < 0 or > 5
            || !double.IsFinite(f.SigmaQ) || f.SigmaQ is < 0 or > 5
            || !double.IsFinite(f.Survival) || f.Survival is < 0 or > 1
            || f.ScatterRayCount is < 1 or > 1_000_000
            || !double.IsFinite(f.UnusedParameter4) || !double.IsFinite(f.UnusedParameter5) || !double.IsFinite(f.UnusedParameter6)
            || f.Model == NonSequentialGaussianModel.Isotropic && (f.SigmaP != f.SigmaQ || f.Survival != 1
                || f.UnusedParameter4 != 0 || f.UnusedParameter5 != 0 || f.UnusedParameter6 != 0))
            || faces.Select(f => f.FaceNumber).Distinct().Count() != faces.Count)
            throw new InvalidDataException("高斯散射需要唯一正面号、有效比例、方向余弦宽度（0 到 5）和射线数。");
        Faces = Array.AsReadOnly(faces.OrderBy(f => f.FaceNumber).ToArray());
    }

    internal NonSequentialGaussianFace? Face(int number) => Faces.FirstOrDefault(f => f.FaceNumber == number);

    internal void Validate(NonSequentialObjectDefinition item, NonSequentialTraceSettings settings,
        IReadOnlyDictionary<Guid, NonSequentialMeshAsset> assets)
    {
        if (item.SurfaceBsdf is not null)
            throw new InvalidDataException("同一对象不能同时定义高斯散射和另一组表面 BSDF。");
        if (item.Parameters is MeshObjectParameters mesh)
        {
            var asset = assets[mesh.MeshAssetId];
            if (asset.HasGeometry)
            {
                var actualFaces = asset.GetGeometry().Triangles.Select(t => t.FaceNumber).ToHashSet();
                if (Faces.Any(f => !actualFaces.Contains(f.FaceNumber)))
                    throw new InvalidDataException("高斯散射引用的网格面不存在。");
            }
        }
        else if (item.Parameters is StandardLensParameters { Gradient: not null, CylinderBlockFaceNumbers: true })
        {
            if (Faces.Any(f => f.FaceNumber is < 1 or > 3 || f.Model != NonSequentialGaussianModel.Isotropic || f.ScatterRayCount != 1))
                throw new NotSupportedException("梯度圆柱仅支持前面、后面和侧面上的单光线各向同性高斯散射。");
            if (item.Enabled && settings.TraceSurfaceScattering && (!settings.SplitFresnelRays || !settings.UsePolarization))
                throw new NotSupportedException("梯度圆柱高斯散射需要偏振和全分裂追迹。");
            return;
        }
        else if (item.Parameters is not PlaneRectangleParameters || Faces.Any(f => f.FaceNumber != 1))
            throw new InvalidDataException("高斯散射需要矩形表面或具有明确面号的网格。");

        var active = Faces.Where(f => f.Fraction > 0).ToArray();
        if (!item.Enabled || !settings.TraceSurfaceScattering || active.Length == 0) return;
        if (settings.UsePolarization || settings.CoherentDetection
            || item.Parameters is not PlaneRectangleParameters { Behavior: NonSequentialSurfaceBehavior.Reflective }
                && item.Parameters is not PlaneRectangleParameters { Behavior: NonSequentialSurfaceBehavior.Refractive, Slide: not null }
            || active.Any(f => f.Fraction != 1 || f.ScatterRayCount != 1 || (f.SigmaP == 0) != (f.SigmaQ == 0)))
            throw new InvalidDataException("当前高斯散射追迹支持非偏振、非相干矩形反射面或位图透射面，散射比例为 1、散射射线数为 1，两个宽度均为正或均为零；其他设置可在表面散射关闭时保留。");
    }

    // Draw a Gaussian in the tangent projection and condition on the outgoing unit disk.
    // The supplied normal faces the specular hemisphere; inputs use the object's local frame.
    internal static Vector3D Sample(NonSequentialGaussianFace face, Vector3D specular, Vector3D normal,
        Random random, Action checkpoint)
    {
        if ((face.SigmaP == 0) != (face.SigmaQ == 0))
            throw new InvalidDataException("单轴零宽度高斯散射尚未支持。");
        if (face.SigmaP == 0 && face.SigmaQ == 0)
        {
            ComputationCancellation.ThrowIfCancellationRequested(); checkpoint();
            return specular;
        }
        var p = specular - normal * Dot(specular, normal);
        if (p.Length < 1e-10) p = Math.Abs(normal.Z) > .9 ? new(1, 0, 0) : new(0, 0, 1);
        var q = Cross(normal, p); q /= q.Length;
        p = Cross(normal, q);
        var center = Math.Clamp(Dot(p, specular), -1, 1);
        for (var attempt = 0; ; attempt++)
        {
            if ((attempt & 63) == 0)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                checkpoint();
            }
            var u = random.NextDouble();
            if (u == 0) continue;
            var radius = Math.Sqrt(-Math.Log(u)); var angle = 2 * Math.PI * random.NextDouble();
            var x = center + face.SigmaP * radius * Math.Cos(angle);
            var y = face.SigmaQ * radius * Math.Sin(angle);
            var squared = x * x + y * y;
            if (squared > 1) continue;
            return p * x + q * y + normal * Math.Sqrt(1 - squared);
        }
    }

    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y,
        a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}
