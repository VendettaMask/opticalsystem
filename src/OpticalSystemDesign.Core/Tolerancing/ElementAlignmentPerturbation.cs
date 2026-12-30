using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Tolerancing;

public enum MechanicalPivot { FrontVertex, RearVertex, FrontEdge, RearEdge, Center }
public enum ElementAlignmentAxis
{
    DecenterX, DecenterY, TiltX, TiltY, TiltZ, Radial, SurfaceRadial,
    RollX, RollY, RollRadial, RollRunoutX, RollRunoutY, RollRunoutRadial
}

internal readonly record struct AlignmentSample(double Value, double Azimuth = Math.PI / 2);

public sealed class ElementAlignmentPerturbation : IScaledRangePerturbation
{
    private readonly ToleranceSampling _sampling;
    private CoordinateSystem[]? _original;
    private SurfaceParaxialSolves? _originalSolves;

    public ElementAlignmentPerturbation(string name, int first, int last, ElementAlignmentAxis axis,
        double minimum, double maximum, bool normalDistribution)
        : this(name, first, last, axis, minimum, maximum, normalDistribution ? ToleranceSampling.Normal() : ToleranceSampling.Uniform) { }

    public ElementAlignmentPerturbation(string name, int first, int last, ElementAlignmentAxis axis,
        double minimum, double maximum, ToleranceSampling sampling,
        MechanicalPivot pivot = MechanicalPivot.FrontVertex, int rollSurface = 0)
    {
        Name = OptimizationGuards.RequireName(name, nameof(name));
        if (first < 1 || last < first) throw new ArgumentOutOfRangeException(nameof(first));
        if (!Enum.IsDefined(axis) || !Enum.IsDefined(pivot)) throw new ArgumentOutOfRangeException(nameof(axis));
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum > maximum)
            throw new ArgumentOutOfRangeException(nameof(minimum));
        First = first;
        Last = last;
        Axis = axis;
        Pivot = pivot;
        RollSurface = rollSurface;
        if (IsRoll && (rollSurface != first && rollSurface != last || IsRunout && first == last))
            throw new ArgumentException("滚转支点面必须是镜组首面或末面，跳动读数需要另一个表面。");
        if (axis == ElementAlignmentAxis.SurfaceRadial && first != last)
            throw new ArgumentException("单面径向偏心不能跨多个表面。");
        if (IsRadial && minimum < 0) throw new ArgumentOutOfRangeException(nameof(minimum));
        Minimum = minimum;
        Maximum = maximum;
        _sampling = sampling;
    }

    public string Name { get; }
    public int First { get; }
    public int Last { get; }
    public ElementAlignmentAxis Axis { get; }
    public MechanicalPivot Pivot { get; }
    public int RollSurface { get; }
    public double Minimum { get; }
    public double Maximum { get; }
    internal bool IsRoll => Axis is >= ElementAlignmentAxis.RollX;
    internal bool IsRunout => Axis is >= ElementAlignmentAxis.RollRunoutX;
    internal bool IsRadial => Axis is ElementAlignmentAxis.Radial or ElementAlignmentAxis.SurfaceRadial
        or ElementAlignmentAxis.RollRadial or ElementAlignmentAxis.RollRunoutRadial;
    internal AlignmentSample Draw(Random random)
    {
        // OpticStudio samples a signed displacement for a zero inner radius.
        // A nonzero inner radius instead specifies an annulus.
        var magnitude = _sampling.Draw(random, IsRadial && Minimum == 0 ? -Maximum : Minimum, Maximum);
        return new(magnitude, IsRadial ? Math.Tau * random.NextDouble() : 0);
    }

    public void Apply(Optic optic) => Apply(optic, new Random(1234));
    public void Apply(Optic optic, Random random) => ApplyOne(optic, Draw(random), false);
    public void ApplyMinimum(Optic optic) => ApplyEndpoint(optic, Minimum);
    public void ApplyMaximum(Optic optic) => ApplyEndpoint(optic, Maximum);
    public void ApplyScaledMinimum(Optic optic, double scale) =>
        ApplyEndpoint(optic, Minimum * VariableRangePerturbation.ValidateScale(scale));
    public void ApplyScaledMaximum(Optic optic, double scale) =>
        ApplyEndpoint(optic, Maximum * VariableRangePerturbation.ValidateScale(scale));

    internal void ApplyEndpoint(Optic optic, double delta) => ApplyOne(optic, new(delta), true);

    private void ApplyOne(Optic optic, AlignmentSample sample, bool endpoint)
    {
        var poses = new ElementAlignmentDraws();
        poses.Add(this, sample);
        _original = optic.SurfaceGroup.Items.Skip(First).Take(Last - First + 1).Select(s => s.CoordinateSystem).ToArray();
        _originalSolves = optic.SurfaceGroup.Items[Last].ParaxialSolves;
        poses.Apply(optic, endpoint);
    }

    public void Revert(Optic optic)
    {
        if (_original is null) return;
        for (var i = 0; i < _original.Length; i++)
            optic.SurfaceGroup.Items[First + i].CoordinateSystem = _original[i];
        optic.SurfaceGroup.Items[Last].ParaxialSolves = _originalSolves;
        _originalSolves = null;
        _original = null;
    }
}

/// <summary>One local coordinate break per group and pivot. Resolve all pivots after thickness errors.</summary>
internal sealed class ElementAlignmentDraws
{
    private readonly record struct Frame(int First, int Last, MechanicalPivot Pivot, int Roll, bool Single);
    private readonly Dictionary<Frame, List<(ElementAlignmentPerturbation Row, AlignmentSample Sample)>> _frames = new();

    internal void Add(ElementAlignmentPerturbation row, AlignmentSample sample)
    {
        var key = new Frame(row.First, row.Last, row.Pivot, row.IsRoll ? row.RollSurface : 0,
            row.Axis == ElementAlignmentAxis.SurfaceRadial);
        if (!_frames.TryGetValue(key, out var rows))
        {
            foreach (var other in _frames.Keys)
                if (!key.Single && !other.Single && key.First <= other.Last && other.First <= key.Last
                    && (key.First < other.First || key.Last > other.Last))
                    throw new InvalidOperationException("Element alignment ranges must be disjoint or nested, outermost first.");
            _frames[key] = rows = [];
        }
        rows.Add((row, sample));
    }

    internal void Apply(Optic optic, bool endpoint = false)
    {
        var surfaces = optic.SurfaceGroup.Items;
        if (_frames.Keys.Any(k => k.Last >= surfaces.Count - 1))
            throw new ArgumentOutOfRangeException(nameof(optic), "Element range must target physical surfaces.");
        // OpticStudio 26.1 uses the front vertex in the TET sensitivity table, but
        // the MPVT position in the actual MC lens. Keep the two paths explicit.
        var frames = _frames.Select(entry =>
        {
            var key = entry.Key;
            var front = surfaces[key.First];
            var rear = surfaces[key.Last];
            var pivot = key.Roll > 0 ? RollGeometry.Center(surfaces[key.Roll])
                : PivotPoint(front, rear, endpoint ? MechanicalPivot.FrontVertex : key.Pivot);
            var pose = new CoordinateSystem(Vector3D.Zero) { IntrinsicXyz = true };
            foreach (var (row, sample) in entry.Value)
            {
                var delta = sample.Value;
                var (sin, cos) = Math.SinCos(sample.Azimuth);
                // Sample all rows; the final assignment of each break parameter wins.
                pose = row.Axis switch
                {
                    ElementAlignmentAxis.DecenterX => pose with { Origin = pose.Origin with { X = delta } },
                    ElementAlignmentAxis.DecenterY => pose with { Origin = pose.Origin with { Y = delta } },
                    ElementAlignmentAxis.Radial or ElementAlignmentAxis.SurfaceRadial =>
                        pose with { Origin = new(delta * cos, delta * sin, 0) },
                    ElementAlignmentAxis.TiltX => pose with { RotationXDegrees = delta },
                    ElementAlignmentAxis.TiltY => pose with { RotationYDegrees = delta },
                    ElementAlignmentAxis.TiltZ => pose with { RotationZDegrees = delta },
                    _ => RollGeometry.Rotate(pose, row, sample, front, rear, pivot)
                };
            }
            var basis = optic.SurfaceGroup.ReferenceFrameBefore(key.First);
            return (key, pivot, pose, basis);
        }).ToArray();
        foreach (var (key, pivot, pose, basis) in frames.OrderBy(f => f.key.Last - f.key.First).ThenByDescending(f => f.key.Single))
        {
            // A Monte Carlo element gets a return coordinate break. The following
            // gap moves to a dummy surface without the rear MAZH solve. Keep the
            // sampled TTHI adjustments and the radius solve on the physical glass.
            if (!endpoint && !key.Single && surfaces[key.Last].ParaxialSolves is { MarginalHeight: not null } solves)
                surfaces[key.Last].ParaxialSolves = solves with { MarginalHeight = null };
            var from = basis with { Origin = pivot };
            var to = basis == CoordinateSystem.Global ? pose with { Origin = pivot + pose.Origin }
                : pose.MoveWithFrame(CoordinateSystem.Global, from);
            for (var i = key.First; i <= key.Last; i++)
                surfaces[i].CoordinateSystem = surfaces[i].CoordinateSystem.MoveWithFrame(from, to);
        }
    }

    private static Vector3D PivotPoint(OpticalSurface front, OpticalSurface rear, MechanicalPivot type)
    {
        static Vector3D Edge(OpticalSurface surface)
        {
            var sag = surface.Geometry.Sag(surface.MechanicalSemiDiameter, 0);
            if (!double.IsFinite(sag)) throw new MechanicalGeometryException("机械边缘超出有效曲面。");
            return surface.CoordinateSystem.ToGlobalPoint(new(0, 0, sag));
        }
        return type switch
        {
            MechanicalPivot.FrontVertex => front.CoordinateSystem.Origin,
            MechanicalPivot.RearVertex => rear.CoordinateSystem.Origin,
            MechanicalPivot.FrontEdge => Edge(front),
            MechanicalPivot.RearEdge => Edge(rear),
            MechanicalPivot.Center => (front.CoordinateSystem.Origin + rear.CoordinateSystem.Origin) * .5,
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }
}
