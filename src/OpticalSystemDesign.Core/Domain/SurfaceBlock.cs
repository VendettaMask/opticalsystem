using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Domain;

/// <summary>A detached, reusable snapshot of interior surfaces in prescription order.</summary>
public sealed class SurfaceBlock
{
    private readonly OpticalSurface[] _rows;
    private readonly RadiusPickup[] _radii;
    private readonly SurfaceValuePickup[] _thicknesses;
    private readonly SurfaceValuePickup[] _semiDiameters;

    public int Count => _rows.Length;

    public SurfaceBlock(Optic source, IReadOnlyList<int> numbers)
    {
        var indices = numbers.Distinct().Order().ToArray();
        var surfaces = source.SurfaceGroup.Items;
        if (indices.Length == 0 || indices[0] <= 0 || indices[^1] >= surfaces.Count - 1)
            throw new ArgumentException("请选择物面与像面之间的表面。");
        var offsets = indices.Select((number, offset) => (number, offset)).ToDictionary(p => p.number, p => p.offset);
        _rows = indices.Select(i => surfaces[i].Clone()).ToArray();
        foreach (var copy in _rows) copy.IsStop = false;

        // Use relative indices so a repeated paste cannot refer to a previous copy.
        SequentialCoordinateEditing.RemapReferences(_rows, n => n == 0 ? -1 :
            offsets.TryGetValue(n, out var offset) ? offset :
            throw new InvalidOperationException("请同时选择坐标间断引用的表面。"));
        bool Internal(int from, int to) => offsets.ContainsKey(from) && offsets.ContainsKey(to);
        _radii = source.Pickups.RadiusPickups.Where(p => Internal(p.SourceSurface, p.TargetSurface))
            .Select(p => p with { SourceSurface = offsets[p.SourceSurface], TargetSurface = offsets[p.TargetSurface] }).ToArray();
        SurfaceValuePickup[] Relative(IEnumerable<SurfaceValuePickup> links) =>
            links.Where(p => Internal(p.SourceSurface, p.TargetSurface))
                .Select(p => p with { SourceSurface = offsets[p.SourceSurface], TargetSurface = offsets[p.TargetSurface] }).ToArray();
        _thicknesses = Relative(source.Pickups.ThicknessPickups);
        _semiDiameters = Relative(source.Pickups.SemiDiameterPickups);
    }

    public void InsertInto(Optic target, int number)
    {
        var group = target.SurfaceGroup;
        if (number <= 0 || number >= group.Items.Count)
            throw new ArgumentOutOfRangeException(nameof(number), "不能在物面之前或像面之后插入。");
        var copies = _rows.Select(row => row.Clone()).ToArray();
        if (copies.Any(row => row.Placement is not null) || group.Items[0].Placement is not null)
        {
            SequentialCoordinateEditing.EnsurePlacements(target);
            foreach (var copy in copies)
                copy.Placement ??= SequentialSurfacePlacement.From(copy.CoordinateSystem) with { Z = 0 };
            SequentialCoordinateEditing.RemapReferences(copies, n => n < 0 ? 0 : number + n);
        }
        var pickups = target.Pickups;
        for (var i = 0; i < Count; i++) pickups.InsertSurface(number);
        group.InsertCopies(number, copies);
        foreach (var p in _radii)
            pickups.LinkRadius(number + p.SourceSurface, number + p.TargetSurface, p.Scale, p.Offset);
        foreach (var p in _thicknesses)
            pickups.SetThicknessPickup(number + p.SourceSurface, number + p.TargetSurface, p.Scale, p.Offset);
        foreach (var p in _semiDiameters)
            pickups.SetSemiDiameterPickup(number + p.SourceSurface, number + p.TargetSurface, p.Scale);
    }
}
