using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>A live template reference and rigid placements of uniform lenses or disjoint Boolean solids.</summary>
public sealed record LensArrayParameters : NonSequentialObjectParameters
{
    public Guid TemplateId { get; }
    public int CountX { get; }
    public int CountY { get; }
    public int CountZ { get; }
    public Vector3D Spacing { get; }
    public Vector3D AxisX { get; }
    public Vector3D AxisY { get; }
    public Vector3D AxisZ { get; }
    public Vector3D Tilt { get; }
    public Vector3D Quadratic { get; }
    public Vector3D Cubic { get; }
    public Vector3D Quartic { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RingArrayLayout? Ring { get; private init; }
    [JsonIgnore] internal IReadOnlyList<CoordinateSystem> Placements { get; }

    [JsonConstructor]
    public LensArrayParameters(Guid templateId, int countX, int countY, int countZ, Vector3D spacing,
        Vector3D axisX, Vector3D axisY, Vector3D axisZ, Vector3D tilt,
        Vector3D quadratic = default, Vector3D cubic = default, Vector3D quartic = default, RingArrayLayout? ring = null)
    {
        if (templateId == Guid.Empty || countX < 1 || countY < 1 || countZ < 1 || (long)countX * countY * countZ > 1000
            || new[] { spacing, axisX, axisY, axisZ, tilt, quadratic, cubic, quartic }.Any(v => !double.IsFinite(v.Length)))
            throw new InvalidDataException("透镜阵列需要有效模板、有限坐标和 1 到 1000 个实例。");
        if (axisX.Length == 0 || axisY.Length == 0 || axisZ.Length == 0
            || Math.Abs(Dot(Cross(axisX / axisX.Length, axisY / axisY.Length), axisZ / axisZ.Length)) < 1e-10)
            throw new InvalidDataException("阵列三个方向必须非零且线性独立。");
        TemplateId = templateId; CountX = countX; CountY = countY; CountZ = countZ; Spacing = spacing;
        AxisX = axisX; AxisY = axisY; AxisZ = axisZ; Tilt = tilt; Quadratic = quadratic; Cubic = cubic; Quartic = quartic; Ring = ring;
        if (ring is not null)
        {
            if (countY != 1 || countZ != 1 || spacing != default || tilt != default
                || quadratic != default || cubic != default || quartic != default)
                throw new InvalidDataException("环形阵列与笛卡尔阵列参数不能同时启用。");
            Placements = ring.CreatePlacements(countX);
            return;
        }
        double Offset(int i, double a, double b, double c, double d) => i * (a + i * (b + i * (c + i * d)));
        double[] Distances(int n, double a, double b, double c, double d)
        {
            var values = Enumerable.Range(0, n).Select(i => Offset(i, a, b, c, d)).ToArray();
            if (values.Any(x => !double.IsFinite(x) || Math.Abs(x) > 1e9) || values.Zip(values.Skip(1)).Any(p => p.Second <= p.First))
                throw new InvalidDataException("阵列相邻间距须为正，不能折叠或超过坐标范围。");
            return values;
        }
        var xs = Distances(countX, spacing.X, quadratic.X, cubic.X, quartic.X);
        var ys = Distances(countY, spacing.Y, quadratic.Y, cubic.Y, quartic.Y);
        var zs = Distances(countZ, spacing.Z, quadratic.Z, cubic.Z, quartic.Z);
        Placements = Array.AsReadOnly((from z in zs
                                       from y in ys
                                       from x in xs
                                       select new CoordinateSystem(x * axisX / axisX.Length + y * axisY / axisY.Length + z * axisZ / axisZ.Length, tilt.X, tilt.Y, tilt.Z)
                                       { IntrinsicXyz = true }).ToArray());
    }

    internal StandardLensParameters Element(IReadOnlyDictionary<Guid, NonSequentialObjectDefinition> objects)
    {
        if (!objects.TryGetValue(TemplateId, out var item) || item.Parameters is not StandardLensParameters { Fresnel: null, Toroid: null, Behavior: NonSequentialSurfaceBehavior.Refractive } lens
            || lens.Waveplate is not null || lens.Grating is not null || lens.BulkScatter is not null || lens.GaussianScattering is not null
            || lens.IdealCoatings is not null || lens.LambertianSettings is not null || item.SurfaceBsdf is not null || item.ContainingObjectId is not null)
            throw new NotSupportedException("透镜阵列目前需要普通均匀透镜模板；相位、散射、逐面膜和嵌套组合尚未接通。");
        return lens;
    }
    internal StandardLensParameters Element(NonSequentialDocument document)
    {
        if (!document.TryFindObject(TemplateId, out var item) || item.Parameters is not StandardLensParameters lens)
            throw new InvalidDataException("透镜阵列缺少实际模板。");
        return lens;
    }

    internal NonSequentialObjectDefinition Template(NonSequentialDocument document) => document.FindObject(TemplateId);
    internal static bool RequiresSharedLensMedium(NonSequentialDocument? document) =>
        document?.Objects.Any(o => o.Parameters is LensArrayParameters { Ring.SharedLensMedium: true }) == true;

    internal LensArrayParameters WithNativeRingMedium(NonSequentialObjectDefinition template)
    {
        if (Ring is null || template.Parameters is not StandardLensParameters lens || !SupportsSharedMedium(lens))
            return this;
        // Opt in only when overlap or contact is independently proven, never
        // to bypass a small positive gap or an inconclusive bound.
        for (var i = 1; i < Placements.Count; i++)
            for (var j = 0; j < i; j++)
            {
                Services.ComputationCancellation.ThrowIfCancellationRequested();
                if (CertifiedContactOrOverlap(lens, i, j)) return this with { Ring = Ring with { SharedLensMedium = true } };
            }
        return this;
    }

    private static bool SupportsSharedMedium(StandardLensParameters lens) =>
        lens is { InnerRadiusMillimeters: 0, FrontConic: 0, BackConic: 0, FrontRadiusMillimeters: > 0, BackRadiusMillimeters: < 0 }
        && (lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters) == lens.SemiDiameterMillimeters
        && (lens.FrontClearRadius ?? lens.SemiDiameterMillimeters) == lens.SemiDiameterMillimeters
        && (lens.BackClearRadius ?? lens.SemiDiameterMillimeters) == lens.SemiDiameterMillimeters;

    private bool CertifiedContactOrOverlap(StandardLensParameters lens, int i, int j)
    {
        var a = Placements[i];
        var b = Placements[j];
        var thickness = lens.CenterThicknessMillimeters;
        var radius = lens.SemiDiameterMillimeters;
        var ca = a.ToGlobalPoint(new(0, 0, thickness / 2));
        var cb = b.ToGlobalPoint(new(0, 0, thickness / 2));
        if ((cb - ca).Length <= 1e-7) return false;
        var point = (ca + cb) / 2;
        bool StrictlyInside(CoordinateSystem frame)
        {
            var p = frame.ToLocalPoint(point);
            var r2 = p.X * p.X + p.Y * p.Y;
            if (Math.Sqrt(r2) + 1e-7 >= radius) return false;
            double Sag(double r) => r2 / (r + Math.Sqrt(r * r - r2));
            return p.Z > Sag(lens.FrontRadiusMillimeters) + 1e-7
                && thickness - p.Z > Sag(-lens.BackRadiusMillimeters) + 1e-7;
        }
        if (StrictlyInside(a) && StrictlyInside(b)) return true;
        if (Ring is not { Mode: 0, Beta: 0 } ring) return false;
        // Distinct analytic case: exact external tangency between parallel
        // cylindrical rims. Compare defining parameters, not rounded cosines.
        var arcA = i * ring.Delta / CountX;
        var arcB = j * ring.Delta / CountX;
        var radiusA = ring.Radius + ring.Epsilon * Math.Floor(arcA / 360);
        var radiusB = ring.Radius + ring.Epsilon * Math.Floor(arcB / 360);
        var arc = Math.Abs(arcA - arcB) % 360;
        return arc == 0 && Math.Abs(radiusA - radiusB) == 2 * radius
            || arc == 180 && Math.Abs(radiusA + radiusB) == 2 * radius
            || arc is 60 or 300 && radiusA == radiusB && Math.Abs(radiusA) == 2 * radius;
    }

    public string Material(NonSequentialDocument document) => Template(document).Parameters switch
    {
        StandardLensParameters lens => document.ResolveLensMaterial(lens),
        BooleanSolidParameters solid => solid.Material,
        _ => throw new NotSupportedException("阵列模板不是受支持的均匀实体。")
    };

    internal (Vector3D Min, Vector3D Max)[] Bounds(StandardLensParameters lens)
    {
        var b = StandardLensBoundary.Bounds(lens);
        return Bounds(new(-b.X, -b.Y, b.MinZ), new(b.X, b.Y, b.MaxZ));
    }
    internal (Vector3D Min, Vector3D Max)[] Bounds(Vector3D minimum, Vector3D maximum)
    {
        return Placements.Select(frame =>
        {
            var corners = (from x in new[] { minimum.X, maximum.X }
                           from y in new[] { minimum.Y, maximum.Y }
                           from z in new[] { minimum.Z, maximum.Z }
                           select frame.ToGlobalPoint(new(x, y, z))).ToArray();
            return (new Vector3D(corners.Min(p => p.X), corners.Min(p => p.Y), corners.Min(p => p.Z)),
                new Vector3D(corners.Max(p => p.X), corners.Max(p => p.Y), corners.Max(p => p.Z)));
        }).ToArray();
    }
    internal void Validate(NonSequentialDocument document, IReadOnlyDictionary<Guid, NonSequentialObjectDefinition> objects)
    {
        var boolean = objects.TryGetValue(TemplateId, out var template) && template.Parameters is BooleanSolidParameters;
        if (Ring?.SharedLensMedium == true && (boolean || !SupportsSharedMedium(Element(objects))))
            throw new NotSupportedException("Shared ring media require homogeneous spherical biconvex lenses with straight rims.");
        (Vector3D Min, Vector3D Max)[] boxes;
        NonSequentialArrayEnvelope? envelope = null;
        if (boolean)
        {
            var solid = (BooleanSolidParameters)template!.Parameters;
            if (solid.Behavior != NonSequentialSurfaceBehavior.Refractive || template.ContainingObjectId is not null
                || HasOptics(template) || solid.ParentIds.Any(id => !objects.TryGetValue(id, out var p) || HasOptics(p)))
                throw new NotSupportedException("布尔阵列模板目前需要均匀折射实体，不承接模板及父面的膜层、光栅、散射或波片。");
            boxes = NonSequentialDocumentTracer.BooleanArrayInstanceBounds(document, this, solid);
            envelope = NonSequentialArrayEnvelope.Create(document, solid);
            // STAROPT validates metadata, attaches checked geometry bytes, then
            // validates again before exposing a scene. Projection needs those bytes.
            if (solid.ParentIds.Any(id => objects[id].Parameters is MeshObjectParameters mesh
                && !document.FindMeshAsset(mesh.MeshAssetId).HasGeometry)) return;
        }
        else boxes = Bounds(Element(objects));
        // Conservative certificate: reject potentially overlapping instances rather than invent medium precedence.
        for (var i = 0; i < boxes.Length; i++) for (var j = 0; j < i; j++)
        {
            Services.ComputationCancellation.ThrowIfCancellationRequested();
            var a = boxes[i]; var b = boxes[j];
            if (a.Min.X < b.Max.X + 1e-7 && b.Min.X < a.Max.X + 1e-7 && a.Min.Y < b.Max.Y + 1e-7 && b.Min.Y < a.Max.Y + 1e-7
                && a.Min.Z < b.Max.Z + 1e-7 && b.Min.Z < a.Max.Z + 1e-7
                && (envelope is null || !envelope.Separates(Placements[i], Placements[j]))
                && (boolean || !CylinderSeparates(Element(objects), Placements[i], Placements[j]))
                && !(Ring?.SharedLensMedium == true && CertifiedContactOrOverlap(Element(objects), i, j)))
                throw new NotSupportedException("透镜阵列实例的包围盒重叠；尚未认证相交实例的介质传播。");
        }
    }
    // The exact rotational lens is inside this circular cylinder. A separated
    // projection proves disjoint solids even when rotated Cartesian boxes overlap.
    private static bool CylinderSeparates(StandardLensParameters lens, CoordinateSystem a, CoordinateSystem b)
    {
        var bounds = StandardLensBoundary.Bounds(lens);
        var center = new Vector3D(0, 0, (bounds.MinZ + bounds.MaxZ) / 2);
        var delta = b.ToGlobalPoint(center) - a.ToGlobalPoint(center);
        if (delta.Length == 0) return false;
        var axis = delta / delta.Length;
        double Extent(CoordinateSystem frame)
        {
            var n = frame.ToLocalDirection(axis);
            return bounds.X * Math.Sqrt(n.X * n.X + n.Y * n.Y) + (bounds.MaxZ - bounds.MinZ) / 2 * Math.Abs(n.Z);
        }
        return delta.Length > Extent(a) + Extent(b) + 1e-7;
    }
    private static bool HasOptics(NonSequentialObjectDefinition item) => item.SurfaceBsdf is not null
        || item.Parameters.Waveplate is not null || item.Parameters.Grating is not null || item.Parameters.IdealCoatings is not null
        || item.Parameters.BulkScatter is not null || item.Parameters.LambertianSettings is not null || item.Parameters.GaussianScattering is not null;
    private static Vector3D Cross(Vector3D a, Vector3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    private static double Dot(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}
