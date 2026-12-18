using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Propagation;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.StrayLight;

/// <summary>Mechanical datum is the first sequential interface. No source, coating,
/// detector, polarization or non-sequential conversion is needed to form a section.</summary>
public sealed class LensSection
{
    public sealed record Face(int SourceSurfaceNumber, double VertexZMillimeters, double SemiDiameterMillimeters,
        double MechanicalSemiDiameterMillimeters, bool IsStop, RadialProfile? Profile)
    {
        public double? ApertureRadius { get; init; }
        // Innermost usable radius of an originally plano face, including
        // the prescribed chip zone. A ground rim on a curved cap uses CapRadius.
        internal double? PlaneLandStart { get; init; }
        public bool HasOpening => IsStop || ApertureRadius != null;
    }
    private readonly bool[] _air;
    public IReadOnlyList<Face> Interfaces { get; private set; }
    internal static void SetOpening(Optic lens, int surface, double radius)
    {
        var face = lens.SurfaceGroup.Items[surface];
        face.SemiDiameter = radius;
        face.PhysicalAperture = new CircularAperture(radius);
    }
    internal void SetIris(Optic lens, int surface, double radius)
    {
        SetOpening(lens, surface, radius);
        Interfaces = Array.AsReadOnly(Interfaces.Select(f => f.SourceSurfaceNumber == surface
            ? f with { SemiDiameterMillimeters = radius, ApertureRadius = radius } : f).ToArray());
    }
    public bool IsAmbientRegion(int index) => _air[index];
    public double MinimumZ { get; }
    public double MaximumZ { get; }
    public double SensorZ { get; }
    public bool HasLands { get; }
    // Thickness of the glass following this face, measured at the finished OD.
    public double? EdgeAfter(int index)
    {
        if (_air[index]) return null;
        var a = Interfaces[index].Profile!;
        var b = Interfaces[index + 1].Profile!;
        double r = Math.Min(a.Radius, b.Radius);
        return b.Z(r) - a.Z(r);
    }
    internal IReadOnlyList<BarrelDesign.Glass> Groups { get; }
    public Vector3D EvaluateSurfacePoint(int index, double fraction, double azimuth)
    {
        var f = Interfaces[index];
        var r = f.MechanicalSemiDiameterMillimeters * fraction;
        return new(r * Math.Cos(azimuth), r * Math.Sin(azimuth), f.Profile?.Z(r) ?? f.VertexZMillimeters);
    }
    internal (double Low, double High) RadialZBounds(int index, double from, double? to = null)
    {
        var p = Interfaces[index].Profile!;
        return p.Bounds(from, to ?? p.Radius);
    }

    internal static void Validate(Optic lens)
    {
        var surfaces = lens.SurfaceGroup.Items;
        if (lens.ImageSpaceAfocal || surfaces.Count is < 4 or > 514)
            throw new NotSupportedException("自动镜筒要求有像面的纯折射镜头。");
        var frame = surfaces[1].CoordinateSystem;
        foreach (var s in surfaces.Skip(1))
        {
            var p = frame.ToLocalPoint(s.CoordinateSystem.Origin);
            var axis = frame.ToLocalDirection(s.CoordinateSystem.ToGlobalDirection(new(0, 0, 1)));
            if (Math.Abs(p.X) + Math.Abs(p.Y) > 1e-9 || (axis - new Vector3D(0, 0, 1)).Length > 1e-10)
                throw new NotSupportedException("自动镜筒要求镜片和像面共轴。");
            if (s.Geometry is not (PlaneGeometry or StandardGeometry or EvenAsphereGeometry or OddAsphereGeometry)
                || s.InteractionModel is not RefractiveReflectiveInteractionModel { IsReflective: false }
                || s.MaterialAfter.PropagationModel is not HomogeneousPropagationModel || s.ScatteringModel != null)
                throw new NotSupportedException($"S{s.Number} 不是受支持的共轴均匀介质折射面。");
        }
    }

    internal LensSection(Optic lens, HousingSettings settings, ImagingBundle bundle, bool flat, bool refit)
    {
        var surfaces = lens.SurfaceGroup.Items;
        var frame = surfaces[1].CoordinateSystem;
        SensorZ = frame.ToLocalPoint(surfaces[^1].CoordinateSystem.Origin).Z;
        int n = surfaces.Count - 2;
        string Medium(int i) => JsonSerializer.Serialize(ComponentSnapshotFactory.FromMaterial(surfaces[i].MaterialAfter));
        var ambient = Medium(0);
        _air = Enumerable.Range(1, n).Select(i => Medium(i) == ambient).ToArray();
        if (!_air[^1]) throw new NotSupportedException("镜组前后外部介质不一致，无法确定独立镜片。");
        var faces = new Face[n];
        for (int i = 0; i < n; i++)
        {
            var s = surfaces[i + 1];
            double clear = s.PhysicalAperture switch
            {
                CircularAperture c => Math.Max(s.SemiDiameter, c.Radius),
                AnnularAperture a => Math.Max(s.SemiDiameter, a.OuterRadius),
                OffsetRadialAperture d => Math.Max(s.SemiDiameter, Math.Sqrt(d.OffsetX * d.OffsetX + d.OffsetY * d.OffsetY) + d.OuterRadius),
                _ when PhysicalApertureBoundsCalculator.TryGetBounds(s.PhysicalAperture, out var bounds) =>
                    Math.Max(s.SemiDiameter, Math.Sqrt(Math.Max(bounds.XMinimum * bounds.XMinimum, bounds.XMaximum * bounds.XMaximum)
                        + Math.Max(bounds.YMinimum * bounds.YMinimum, bounds.YMaximum * bounds.YMaximum))),
                _ => s.SemiDiameter
            };
            var z = frame.ToLocalPoint(s.CoordinateSystem.Origin).Z;
            bool glass = !_air[i] || i > 0 && !_air[i - 1];
            if (glass && settings.Finish != Finish.Bare && settings.MountLand > 0 &&
                !s.IsStop && s.PhysicalAperture == null && !s.SemiDiameterDefinesPhysicalAperture)
            {
                var measured = bundle.SurfaceRadii[i + 1];
                if (measured > 0) clear = refit && s.ChipZone == 0 ? measured + settings.Margin : Math.Max(clear, measured);
            }
            bool opening = s.IsStop || !glass && (s.PhysicalAperture != null || s.SemiDiameterDefinesPhysicalAperture);
            bool plane = s.Geometry is PlaneGeometry || s.Geometry is StandardGeometry g &&
                (Math.Abs(g.Radius) < 1e-12 || double.IsInfinity(g.Radius));
            if (opening && !glass && settings.Finish != Finish.Bare &&
                (s.PhysicalAperture is not (null or CircularAperture) || !plane))
                throw new NotSupportedException($"S{s.Number} 独立光阑要求平面同轴圆孔。");
            double? aperture = opening ? s.PhysicalAperture switch
            {
                CircularAperture hole => hole.Radius,
                null => s.SemiDiameter,
                _ => (double?)null
            } : null;
            if (!glass && aperture is double stop) clear = stop;
            if ((glass || opening) && !(clear > 0))
                throw new NotSupportedException($"S{s.Number} 缺少有效通光半径。");
            faces[i] = new(i + 1, z, clear, s.MechanicalSemiDiameter, s.IsStop, null)
            { ApertureRadius = aperture, PlaneLandStart = glass && plane ? clear + s.ChipZone : null };
        }
        var groups = new List<BarrelDesign.Glass>();
        for (int i = 0; i < n - 1;)
        {
            if (_air[i]) { i++; continue; }
            int first = i;
            do { i++; } while (!_air[i]);
            var group = faces[first..(i + 1)];
            // Preserve any prescribed radial extension before allowing a ground land.
            double clear = group.Max(f => f.SemiDiameterMillimeters + surfaces[f.SourceSurfaceNumber].ChipZone);
            double original = group.Max(f => f.MechanicalSemiDiameterMillimeters);
            double radius = Math.Max(original, clear + settings.MountLand);
            if (refit)
            {
                // Keep explicit extra stock. Only an unmasked drawing outline can be re-estimated.
                double stock = group.Where(f => f.MechanicalSemiDiameterMillimeters >
                    surfaces[f.SourceSurfaceNumber].SemiDiameter + 1e-9)
                    .Select(f => f.MechanicalSemiDiameterMillimeters).DefaultIfEmpty().Max();
                radius = Math.Max(stock, clear + settings.MountLand);
            }
            bool bare = settings.Finish == Finish.Bare;
            if (!bare && radius - clear - settings.Margin < .15 - 1e-9)
                throw new NotSupportedException($"S{first + 1}–S{i + 1} 安装边不足。通光余量外还需至少 0.15 mm 支承和避边空间。");
            for (int j = first; j <= i; j++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                var s = surfaces[j + 1]; var f = faces[j];
                double outer = bare ? f.MechanicalSemiDiameterMillimeters : radius;
                if (!bare && settings.MountLand == 0 && Math.Abs(s.MechanicalSemiDiameter - radius) > 1e-9)
                    throw new NotSupportedException($"S{s.Number} 的机械半径与同组镜片不一致，请先定义圆柱外缘。");
                double cap = flat ? f.SemiDiameterMillimeters : outer;
                RadialProfile profile;
                try { profile = new(s.Geometry, f.VertexZMillimeters, cap, outer); }
                catch (InvalidDataException ex) { throw new InvalidDataException($"S{j + 1} · {ex.Message}", ex); }
                if (!flat && j > first && !faces[j - 1].Profile!.Clears(profile))
                    throw new NotSupportedException($"S{j}–S{j + 1} 玻璃内部存在交叠或无法确认正厚度。");
                faces[j] = f with { MechanicalSemiDiameterMillimeters = outer, Profile = profile };
                if (!bare)
                {
                    var mask = s.PhysicalAperture;
                    s.SemiDiameter = f.SemiDiameterMillimeters;
                    if (mask != null) s.PhysicalAperture = mask;
                    s.MechanicalSemiDiameter = outer;
                    if (s.PhysicalAperture == null && s.SemiDiameter < outer)
                        s.PhysicalAperture = new CircularAperture(s.SemiDiameter);
                }
            }
            if (!flat && groups.Count > 0)
            {
                var prev = groups[^1];
                if (!faces[prev.Last].Profile!.Clears(faces[first].Profile!))
                    throw new NotSupportedException($"S{prev.Last + 1}–S{first + 1} 空气间隔内镜片交叠或无法确认正间隙。");
            }
            groups.Add(new(first, i, clear, original));
        }
        if (groups.Count == 0) throw new NotSupportedException("未找到可支承的实体镜片。");
        if (flat) FitLands(lens, faces, groups, settings);
        var extent = faces.Where(f => f.Profile != null || f.HasOpening).Select(f => f.Profile?.Bounds(0, f.MechanicalSemiDiameterMillimeters)
            ?? (Low: f.VertexZMillimeters, High: f.VertexZMillimeters)).ToArray();
        MinimumZ = extent.Min(p => p.Low);
        MaximumZ = extent.Max(p => p.High);
        if (!(SensorZ > MaximumZ)) throw new NotSupportedException("像面与镜组机械包络重叠。");
        Groups = groups.AsReadOnly();
        Interfaces = Array.AsReadOnly(faces);
        HasLands = flat;
        if (settings.Finish != Finish.Bare)
            for (int i = 0; i < n; i++)
                if (EdgeAfter(i) is double edge && edge < settings.MinimumEdge - 1e-9)
                    throw new NotSupportedException($"S{i + 1}–S{i + 2} 镜片边厚 {edge:G5} mm 小于 {settings.MinimumEdge:G5} mm。");
    }

    // On each face choose where the curved cap ends and the flat stock begins.
    // Adjacent decisions share a surface. Backtrack a complete feasible chain
    // rather than resizing one face and invalidating its preceding neighbour.
    private sealed record Choice(RadialProfile Profile, double Cost, Choice? Previous);
    private static void FitLands(Optic lens, Face[] faces, List<BarrelDesign.Glass> groups, HousingSettings settings)
    {
        var indices = groups.SelectMany(g => Enumerable.Range(g.First, g.Last - g.First + 1)).ToArray();
        var byFace = groups.SelectMany(g => Enumerable.Range(g.First, g.Last - g.First + 1).Select(i => (i, g))).ToDictionary(x => x.i, x => x.g);
        List<Choice> chain = [];
        for (int k = 0; k < indices.Length; k++)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            int i = indices[k]; var f = faces[i]; var group = byFace[i];
            double lo = f.SemiDiameterMillimeters + lens.SurfaceGroup.Items[i + 1].ChipZone;
            double hi = group.Clear + settings.Margin;
            var candidates = new List<Choice>();
            var radii = Enumerable.Range(0, 9).Select(n => lo + (hi - lo) * n / 8)
                .Concat(indices.Skip(Math.Max(0, k - 1)).Take(3).Select(j => faces[j].SemiDiameterMillimeters))
                .Append(group.Clear).Where(r => r >= lo && r <= hi).Distinct().Order();
            int previous = k == 0 ? -1 : indices[k - 1];
            bool gap = k > 0 && group.First == i;
            double bestEdge = double.NegativeInfinity;
            foreach (double r in radii)
            {
                RadialProfile p;
                try { p = new(lens.SurfaceGroup.Items[i + 1].Geometry, f.VertexZMillimeters, r, f.MechanicalSemiDiameterMillimeters); }
                catch (InvalidDataException) { continue; }
                double extension = r - lo;
                if (k == 0) { candidates.Add(new(p, extension, null)); continue; }
                foreach (var link in chain)
                {
                    var prev = link.Profile;
                    if (!prev.Clears(p)) continue;
                    double edge = p.Z(p.Radius) - prev.Z(prev.Radius);
                    bestEdge = Math.Max(bestEdge, edge);
                    if (gap && edge < settings.MinimumWeb + 2 * BarrelDesign.MinimumRelief - 1e-9) continue;
                    if (!gap && edge < settings.MinimumEdge - 1e-9) continue;
                    candidates.Add(new(p, link.Cost + extension, link));
                    break;
                }
            }
            if (candidates.Count == 0)
            {
                string why = !double.IsFinite(bestEdge) ? "曲面间隙无法确认" : gap ?
                    $"隔圈实体厚度不足，候选外缘间距最大 {bestEdge:G5} mm，含退让需 {settings.MinimumWeb + 2 * BarrelDesign.MinimumRelief:G5} mm" :
                    $"镜片边厚不足，候选最大 {bestEdge:G5} mm，要求 {settings.MinimumEdge:G5} mm";
                throw new NotSupportedException($"S{previous + 1}–S{i + 1} {why}。");
            }
            chain = candidates.OrderBy(c => c.Cost).ToList();
        }
        Choice? best = chain[0];
        for (int k = indices.Length - 1; k >= 0; k--)
        {
            int i = indices[k];
            faces[i] = faces[i] with { Profile = best!.Profile };
            best = best.Previous;
        }
    }
}
