using System.Runtime.CompilerServices;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>A closed sweep of a standard lens section about an axis parallel to the lens axis.
/// Both the section and sweep axis are expressed in object coordinates. The parent supplies
/// its intrinsic shape only, independent of its own position and surface interactions.</summary>
public sealed record SweptObjectParameters(Guid ParentId, Vector3D Center, Vector3D Axis, Vector3D Plane,
    double AngleDegrees, string Material = "Air",
    NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Refractive,
    double ChordTolerance = 0) : NonSequentialObjectParameters
{
    internal void Validate(NonSequentialObjectDefinition parent)
    {
        if (parent.Parameters is not StandardLensParameters { Fresnel: null, Toroid: null, InnerRadiusMillimeters: 0 } lens
            || (lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters
            || (lens.FrontClearRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters
            || (lens.BackClearRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters)
            throw new NotSupportedException("扫掠截面需要无内孔、无台阶且前后等口径的标准透镜。");
        if (Axis.X != 0 || Axis.Y != 0 || Axis.Z == 0 || !double.IsFinite(Axis.Z)
            || Plane.Z != 0 || !(Plane.Length > 0 && double.IsFinite(Plane.Length)))
            throw new NotSupportedException("扫掠轴必须平行于透镜局部 Z 轴，截面方向必须是非零 XY 向量。");
        if (!double.IsFinite(Center.Length) || !(Math.Abs(AngleDegrees) is > 0 and <= 360)
            || !(ChordTolerance >= 0 && double.IsFinite(ChordTolerance)) || string.IsNullOrWhiteSpace(Material)
            || !Enum.IsDefined(Behavior))
            throw new InvalidDataException("扫掠中心、有向角、材料或弦高公差无效。");
        var section = new SweepSection(this, lens);
        if (!(section.HalfWidth > 0 && section.Radius > section.HalfWidth))
            throw new InvalidDataException("截面必须与父对象相交，且不能跨越旋转轴。");
        if (section.Slices > 2048)
            throw new InvalidDataException("扫掠体的弦高公差超出三维显示面片预算。");
    }

    // Both inputs are immutable records. Parent edits replace the lens even
    // when the sweep itself keeps the same stable reference.
    private static readonly ConditionalWeakTable<SweptObjectParameters, ConditionalWeakTable<StandardLensParameters, SweepSection>> Sections = new();

    internal SweepSection Section(NonSequentialDocument document)
    {
        var lens = (StandardLensParameters)document.FindObject(ParentId).Parameters;
        var byLens = Sections.GetValue(this, static _ => new());
        return byLens.GetValue(lens, CreateSection);
    }

    private SweepSection CreateSection(StandardLensParameters lens) => new(this, lens);
}

internal sealed class SweepSection
{
    internal readonly Vector3D Center, Start;
    internal readonly double Radius, HalfWidth, Offset, Turn, MinZ, MaxZ, Thickness;
    internal readonly StandardGeometry Front, Back;
    internal readonly bool FlipRims;
    internal readonly double Slices;
    internal bool Full => Math.Abs(Turn) == Math.Tau;

    internal SweepSection(SweptObjectParameters sweep, StandardLensParameters lens)
    {
        // Project the optical axis onto the cutting plane. Its signed transverse
        // separation from this plane contributes to both conics, even at the apex.
        Center = sweep.Center with { Z = 0 };
        var plane = sweep.Plane / sweep.Plane.Length;
        var projection = plane.X * Center.X + plane.Y * Center.Y;
        Radius = Math.Abs(projection);
        Start = projection > 0 ? -plane : plane;
        Offset = plane.X * Center.Y - plane.Y * Center.X;
        HalfWidth = Math.Sqrt(lens.SemiDiameterMillimeters * lens.SemiDiameterMillimeters - Offset * Offset);
        Thickness = lens.CenterThicknessMillimeters;
        Front = new(lens.FrontRadiusMillimeters, lens.FrontConic);
        Back = new(lens.BackRadiusMillimeters, lens.BackConic);
        var bounds = StandardLensBoundary.Bounds(lens);
        MinZ = bounds.MinZ;
        MaxZ = bounds.MaxZ;
        Turn = Math.Sign(sweep.Axis.Z) * (sweep.AngleDegrees / 180) * Math.PI;
        FlipRims = projection * sweep.Axis.Z < 0;
        var chord = sweep.ChordTolerance;
        var step = chord > 0 ? 4 * Math.Asin(Math.Sqrt(Math.Min(1, chord / (2 * (Radius + HalfWidth))))) : Math.Tau;
        Slices = Math.Max(1, Math.Ceiling(Math.Abs(Turn) / Math.Min(step, Math.Tau / 128)));
    }

    internal Vector3D Radial(double angle) => new(
        Start.X * Math.Cos(angle) - Start.Y * Math.Sin(angle),
        Start.Y * Math.Cos(angle) + Start.X * Math.Sin(angle), 0);

    internal bool InArc(Vector3D radial)
    {
        if (Full) return true;
        var a = Math.Sign(Turn) * Math.Atan2(Start.X * radial.Y - Start.Y * radial.X,
            Start.X * radial.X + Start.Y * radial.Y);
        return (a < -1e-14 ? a + Math.Tau : a) <= Math.Abs(Turn) + 1e-14;
    }

    // Drawing only. Caps are filled by adjacent strips so a concave profile
    // remains closed without a fan through the optical medium.
    internal Vector3D[][] Faces()
    {
        const int steps = 32;
        var slices = (int)Slices;
        var faces = new List<Vector3D[]>();
        Vector3D Point(int i, int j, bool rear)
        {
            var radial = Radial(i == slices && Full ? 0 : Turn * i / slices);
            var u = HalfWidth * (2d * j / steps - 1);
            var z = rear ? Thickness + Back.Sag(u, Offset) : Front.Sag(u, Offset);
            return (Center + (Radius + u) * radial) with { Z = z };
        }
        void Add(Vector3D a, Vector3D b, Vector3D c, Vector3D d) =>
            faces.Add(Turn > 0 ? [a, b, c, d] : [d, c, b, a]);
        for (var i = 0; i < slices; i++)
        {
            Services.ComputationCancellation.ThrowIfCancellationRequested();
            for (var j = 0; j < steps; j++)
            {
                Add(Point(i, j, false), Point(i + 1, j, false), Point(i + 1, j + 1, false), Point(i, j + 1, false));
                Add(Point(i, j, true), Point(i, j + 1, true), Point(i + 1, j + 1, true), Point(i + 1, j, true));
            }
            Add(Point(i, 0, false), Point(i, 0, true), Point(i + 1, 0, true), Point(i + 1, 0, false));
            Add(Point(i, steps, false), Point(i + 1, steps, false), Point(i + 1, steps, true), Point(i, steps, true));
        }
        if (!Full)
            for (var j = 0; j < steps; j++)
            {
                Add(Point(0, j, false), Point(0, j + 1, false), Point(0, j + 1, true), Point(0, j, true));
                Add(Point(slices, j, false), Point(slices, j, true), Point(slices, j + 1, true), Point(slices, j + 1, false));
            }
        return faces.ToArray();
    }
}
