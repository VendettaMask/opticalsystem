using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Core.Tolerancing;

public enum ElementAlignmentAxis { DecenterX, DecenterY, TiltX, TiltY }

/// <summary>One TEDX/Y or TETX/Y row. Endpoints are independent even for repeated axes.</summary>
public sealed class ElementAlignmentPerturbation : IScaledRangePerturbation
{
    private readonly ToleranceSampling _sampling;
    private CoordinateSystem[]? _original;

    public ElementAlignmentPerturbation(string name, int first, int last, ElementAlignmentAxis axis,
        double minimum, double maximum, bool normalDistribution)
        : this(name, first, last, axis, minimum, maximum, normalDistribution ? ToleranceSampling.Normal() : ToleranceSampling.Uniform) { }

    public ElementAlignmentPerturbation(string name, int first, int last, ElementAlignmentAxis axis,
        double minimum, double maximum, ToleranceSampling sampling)
    {
        Name = OptimizationGuards.RequireName(name, nameof(name));
        if (first < 1 || last < first) throw new ArgumentOutOfRangeException(nameof(first));
        if (!Enum.IsDefined(axis)) throw new ArgumentOutOfRangeException(nameof(axis));
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum > maximum)
            throw new ArgumentOutOfRangeException(nameof(minimum));
        First = first;
        Last = last;
        Axis = axis;
        Minimum = minimum;
        Maximum = maximum;
        _sampling = sampling;
    }

    public string Name { get; }
    public int First { get; }
    public int Last { get; }
    public ElementAlignmentAxis Axis { get; }
    public double Minimum { get; }
    public double Maximum { get; }
    internal double Draw(Random random) => _sampling.Draw(random, Minimum, Maximum);

    public void Apply(Optic optic) => Apply(optic, new Random(1234));
    public void Apply(Optic optic, Random random) => ApplyEndpoint(optic, Draw(random));
    public void ApplyMinimum(Optic optic) => ApplyEndpoint(optic, Minimum);
    public void ApplyMaximum(Optic optic) => ApplyEndpoint(optic, Maximum);
    public void ApplyScaledMinimum(Optic optic, double scale) =>
        ApplyEndpoint(optic, Minimum * VariableRangePerturbation.ValidateScale(scale));
    public void ApplyScaledMaximum(Optic optic, double scale) =>
        ApplyEndpoint(optic, Maximum * VariableRangePerturbation.ValidateScale(scale));

    internal void ApplyEndpoint(Optic optic, double delta)
    {
        var poses = new ElementAlignmentDraws();
        poses.Add(this, delta);
        _original = optic.SurfaceGroup.Items.Skip(First).Take(Last - First + 1).Select(s => s.CoordinateSystem).ToArray();
        poses.Apply(optic);
    }

    public void Revert(Optic optic)
    {
        if (_original is null) return;
        for (var i = 0; i < _original.Length; i++)
            optic.SurfaceGroup.Items[First + i].CoordinateSystem = _original[i];
        _original = null;
    }
}

/// <summary>One local coordinate break per element range, private to a single manufacturing trial.</summary>
internal sealed class ElementAlignmentDraws
{
    private readonly Dictionary<(int First, int Last), CoordinateSystem> _frames = new();

    internal void Add(ElementAlignmentPerturbation row, double delta)
    {
        var key = (row.First, row.Last);
        if (!_frames.TryGetValue(key, out var pose))
        {
            foreach (var (first, last) in _frames.Keys)
                if (row.First <= last && first <= row.Last && (row.First < first || row.Last > last))
                    throw new InvalidOperationException("Element alignment ranges must be disjoint or nested, outermost first.");
            pose = new CoordinateSystem(Vector3D.Zero) { IntrinsicXyz = true };
        }
        // Sample every row, including overwritten ones, to preserve the random
        // stream. Only the last setting of a given break parameter is physical.
        _frames[key] = row.Axis switch
        {
            ElementAlignmentAxis.DecenterX => pose with { Origin = pose.Origin with { X = delta } },
            ElementAlignmentAxis.DecenterY => pose with { Origin = pose.Origin with { Y = delta } },
            ElementAlignmentAxis.TiltX => pose with { RotationXDegrees = delta },
            ElementAlignmentAxis.TiltY => pose with { RotationYDegrees = delta },
            _ => throw new ArgumentOutOfRangeException(nameof(row))
        };
    }

    internal void Apply(Optic optic)
    {
        if (_frames.Count == 0) return;
        var surfaces = optic.SurfaceGroup.Items;
        if (_frames.Keys.Any(k => k.Last >= surfaces.Count - 1))
            throw new ArgumentOutOfRangeException(nameof(optic), "Element range must target physical surfaces.");
        // Resolve every pivot after thickness errors, before *any* child moves.
        // Folding children into parents realizes parent * child * nominal even
        // when both groups pivot about the same first surface.
        var pivots = _frames.Keys.ToDictionary(k => k, k => surfaces[k.First].CoordinateSystem.Origin);
        foreach (var (key, pose) in _frames.OrderBy(pair => pair.Key.Last - pair.Key.First))
        {
            var pivot = pivots[key];
            var from = new CoordinateSystem(pivot);
            var to = pose with { Origin = pivot + pose.Origin };
            for (var i = key.First; i <= key.Last; i++)
            {
                var surface = surfaces[i];
                surface.CoordinateSystem = surface.CoordinateSystem.MoveWithFrame(from, to);
            }
        }
    }
}
