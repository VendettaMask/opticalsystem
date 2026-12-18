using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>A live, left-to-right solid expression. Letters address ParentIds, irrespective of visibility.</summary>
public sealed record BooleanSolidParameters : NonSequentialObjectParameters
{
    public string Expression { get; private init; }
    public IReadOnlyList<Guid> ParentIds { get; }
    public string Material { get; }
    public NonSequentialSurfaceBehavior Behavior { get; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AnalyticCadReconstruction { get; }

    [JsonConstructor]
    public BooleanSolidParameters(string expression, IReadOnlyList<Guid> parentIds, string material = "Air",
        NonSequentialSurfaceBehavior behavior = NonSequentialSurfaceBehavior.Refractive, bool analyticCadReconstruction = false)
    {
        ArgumentNullException.ThrowIfNull(expression); ArgumentNullException.ThrowIfNull(parentIds);
        if (parentIds.Count is < 1 or > 10) throw new InvalidDataException("组合实体需要有效的父对象和从左到右的布尔表达式。");
        Expression = expression.Trim().ToUpperInvariant();
        ParentIds = Array.AsReadOnly(parentIds.ToArray());
        Material = material; Behavior = behavior;
        AnalyticCadReconstruction = analyticCadReconstruction;
        if (ParentIds.Count is < 1 or > 10 || ParentIds.Distinct().Count() != ParentIds.Count
            || string.IsNullOrWhiteSpace(material) || !Enum.IsDefined(behavior) || Expression.Length is < 1 or > 63
            || Expression.Length % 2 == 0 || Expression.Where((c, i) => i % 2 == 0).Any(c => c < 'A' || c >= 'A' + ParentIds.Count)
            || Expression.Where((c, i) => i % 2 == 1).Any(c => !"+-&^$".Contains(c)))
            throw new InvalidDataException("组合实体需要有效的父对象和从左到右的布尔表达式。");
    }

    // Validate the new expression, retaining all inherited face and transport settings.
    internal BooleanSolidParameters WithExpression(string expression) => this with
    {
        Expression = new BooleanSolidParameters(expression, ParentIds, Material, Behavior, AnalyticCadReconstruction).Expression
    };

    internal Guid FrameId => ParentIds[Expression[0] - 'A'];
    internal static bool RequiresAnalyticArray58(NonSequentialDocument? document) => document is not null
        && document.Objects.Any(o => o.Parameters is BooleanSolidParameters { AnalyticCadReconstruction: true }
            || o.Parameters is LensArrayParameters a && document.TryFindObject(a.TemplateId, out var t) && t.Parameters is BooleanSolidParameters);
    internal static bool RequiresSurfaceTransport56(NonSequentialDocument? document) => document is not null
        && document.Objects.Any(o => o.Parameters is StandardLensParameters { Behavior: NonSequentialSurfaceBehavior.Reflective, Grating: not null }
            || o.Parameters is BooleanSolidParameters b && b.ParentIds.Any(id => document.TryFindObject(id, out var parent)
                && (parent.Parameters.Grating is not null || parent.Parameters.IdealCoatings is not null)));
    internal bool Evaluate(ReadOnlySpan<bool> inside)
    {
        var result = inside[Expression[0] - 'A'];
        for (var i = 1; i < Expression.Length; i += 2)
        {
            var right = inside[Expression[i + 1] - 'A'];
            result = Expression[i] switch { '+' => result || right, '-' => result && !right, '&' => result && right, '^' => result != right, '$' => !result && right, _ => false };
        }
        return result;
    }

    internal void Validate(NonSequentialObjectDefinition item, IReadOnlyDictionary<Guid, NonSequentialObjectDefinition> objects,
        IReadOnlyDictionary<Guid, int> positions,
        IReadOnlyDictionary<Guid, NonSequentialMeshAsset> meshes)
    {
        var ownIndex = positions[item.Id];
        foreach (var id in ParentIds)
        {
            if (!positions.TryGetValue(id, out var index) || index >= ownIndex) throw new InvalidDataException("组合实体的父对象必须位于该对象之前。");
            var parent = objects[id]; var p = parent.Parameters;
            var solid = p is SphereParameters or CylinderParameters or BoxParameters { FrontReferenced: false }
                or StandardLensParameters { Fresnel: null, Toroid: null, Gradient: null, Gradium: null, LayeredCoating: null } or TorusSurfaceParameters { Solid: true };
            if (p is MeshObjectParameters { Gradient: null, StepDisplay: null } m)
                solid = m.TwoSided && meshes.TryGetValue(m.MeshAssetId, out var asset) && asset.IsClosed && asset.IsManifold
                    && asset.IsConnected && asset.IsOrientable && !asset.HasSelfIntersections
                    // STAROPT first deserializes mesh metadata, attaches verified bytes, then validates again.
                    && (!asset.HasGeometry || asset.GetGeometry().Triangles.All(t => t.Interaction == MeshFacetInteraction.Inherit && t.FaceNumber < 1_000_000));
            if (!solid) throw new NotSupportedException("该父对象尚不能用于组合实体的精确体求交。");
            if (AnalyticCadReconstruction && p is not (SphereParameters or CylinderParameters or BoxParameters { FrontReferenced: false } or MeshObjectParameters
                or StandardLensParameters { FrontConic: 0, BackConic: 0, Fresnel: null, Toroid: null }))
                throw new NotSupportedException("CAD 布尔重建只支持平面网格和球面／平面的精确原生父几何，不能替代一般 NURBS 或拟合非球面。");
            if (parent.SurfaceBsdf is not null || p.Waveplate is not null
                || p.GaussianScattering is not null || p.LambertianSettings is { PhysicalFaceNumbers: false } || p.BulkScatter is not null)
                throw new NotSupportedException("组合实体的父对象散射、波片和体传播属性尚未接通。");
            if (p.IdealCoatings is not null && Behavior != NonSequentialSurfaceBehavior.Refractive
                || p.Grating is not null && Behavior == NonSequentialSurfaceBehavior.Absorbing)
                throw new NotSupportedException("组合实体材料交互与父面的膜层或光栅不兼容。");
        }
        if (item.SurfaceBsdf is not null || Waveplate is not null || Grating is not null || GaussianScattering is not null
            || LambertianSettings is not null || BulkScatter is not null || IdealCoatings is not null)
            throw new NotSupportedException("组合实体的散射、膜层和相位属性尚未接通。");
    }
}
