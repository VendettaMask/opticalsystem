using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>The first selected object is the anchor. All selected roots receive one rigid world transform.</summary>
public abstract record NonSequentialTransform
{
    public sealed record Move(Vector3D Value, bool Local = false, bool Absolute = false, bool WithSheets = false) : NonSequentialTransform;
    public sealed record Rotate(Vector3D Axis, double Degrees, Vector3D? WorldCenter = null, bool Local = false) : NonSequentialTransform;
    public sealed record Align(Guid Target, bool X, bool Y, bool Z, bool Orient, bool TargetAxes = false) : NonSequentialTransform;

    public static Matrix3x3 WorldBasis(NonSequentialDocument document, Guid id)
    {
        var x = document.ToWorldDirection(id, new(1, 0, 0));
        var y = document.ToWorldDirection(id, new(0, 1, 0));
        var z = document.ToWorldDirection(id, new(0, 0, 1));
        return new(x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z);
    }

    public static Matrix3x3 RotationMatrix(Vector3D axis, double degrees)
    {
        RequireFinite(axis);
        if (!double.IsFinite(degrees)) throw new ArgumentException("请输入有效数值。");
        if (!(axis.Length > 0) || !double.IsFinite(axis.Length)) throw new ArgumentException("旋转轴必须是非零向量。");
        var (x, y, z) = axis / axis.Length;
        var (sin, cos) = Math.SinCos((degrees % 360) * Math.PI / 180);
        var t = 1 - cos;
        return new(
            t * x * x + cos, t * x * y - z * sin, t * x * z + y * sin,
            t * x * y + z * sin, t * y * y + cos, t * y * z - x * sin,
            t * x * z - y * sin, t * y * z + x * sin, t * z * z + cos);
    }

    public void Apply(NonSequentialDocument document, IReadOnlyList<Guid> selection)
    {
        if (selection.Count == 0) throw new ArgumentException("请选择对象。");
        var selected = selection.ToHashSet();
        var anchor = selection[0];
        var origin = document.ToWorldPoint(anchor, Vector3D.Zero);
        bool FollowsSelection(NonSequentialObjectDefinition item)
        {
            while (item.ReferenceObjectId is Guid parent)
            {
                if (selected.Contains(parent)) return true;
                item = document.FindObject(parent);
            }
            return false;
        }

        var rotation = Matrix3x3.Identity;
        var center = origin;
        var delta = Vector3D.Zero;
        switch (this)
        {
            case Move move:
                RequireFinite(move.Value);
                if (move.Local && move.Absolute) throw new ArgumentException("绝对定位使用全局坐标系。");
                delta = move.Absolute ? move.Value - origin : move.Local ? document.ToWorldDirection(anchor, move.Value) : move.Value;
                if (move.WithSheets)
                {
                    if (selected.Count != 1) throw new ArgumentException("请选择单个球体。");
                    var sheets = document.CoincidentSphericalSheets(anchor).ToArray();
                    if (sheets.Length == 0) throw new InvalidDataException("没有可联动的重合球面。");
                    selected.UnionWith(sheets.Select(s => s.Id));
                }
                break;
            case Rotate rotate:
                center = rotate.WorldCenter ?? origin;
                RequireFinite(center);
                rotation = RotationMatrix(rotate.Local ? document.ToWorldDirection(anchor, rotate.Axis) : rotate.Axis, rotate.Degrees);
                break;
            case Align align:
                if (selected.Contains(align.Target) || FollowsSelection(document.FindObject(align.Target)))
                    throw new ArgumentException("对齐目标不能随所选对象移动。");
                if (!align.X && !align.Y && !align.Z && !align.Orient)
                    throw new ArgumentException("请至少选择一个对齐轴。");
                var target = WorldBasis(document, align.Target);
                var frame = align.TargetAxes ? target : Matrix3x3.Identity;
                var offset = frame.Transpose().Transform(document.ToWorldPoint(align.Target, Vector3D.Zero) - origin);
                delta = frame.Transform(new(align.X ? offset.X : 0, align.Y ? offset.Y : 0, align.Z ? offset.Z : 0));
                if (align.Orient) rotation = target * WorldBasis(document, anchor).Transpose();
                break;
        }

        // Children inherit the same transform through their reference chain, even across unselected intermediate objects.
        var replacements = new List<NonSequentialObjectDefinition>();
        foreach (var id in selected)
        {
            var item = document.FindObject(id);
            if (FollowsSelection(item)) continue;
            var local = item.LocalCoordinateSystem;
            var parent = item.ReferenceObjectId;
            var inverse = parent is Guid reference ? WorldBasis(document, reference).Transpose() : Matrix3x3.Identity;
            var shift = delta;
            var next = local;
            if (rotation != Matrix3x3.Identity)
            {
                var arm = document.ToWorldPoint(id, Vector3D.Zero) - center;
                shift += rotation.Transform(arm) - arm;
                var matrix = inverse * rotation * inverse.Transpose() * local.RotationMatrix();
                // Rx Ry Rz is the transpose of Rz(-z) Ry(-y) Rx(-x). Preserve the imported convention.
                next = CoordinateSystem.FromRotation(local.Origin, local.IntrinsicXyz ? matrix.Transpose() : matrix);
                next = NearestAngles(local, next);
            }
            next = next with { Origin = local.Origin + inverse.Transform(shift) };
            RequireFinite(next.Origin);
            replacements.Add(item with { LocalCoordinateSystem = next });
        }
        document.ReplaceObjects(replacements);
    }

    // Both Euler triples encode the same rotation. Keep a small adjustment near 180°
    // from introducing two spurious half turns in the object table.
    private static CoordinateSystem NearestAngles(CoordinateSystem prior, CoordinateSystem angles)
    {
        var sign = prior.IntrinsicXyz ? -1 : 1;
        var x = sign * angles.RotationXDegrees;
        var y = sign * angles.RotationYDegrees;
        var z = sign * angles.RotationZDegrees;
        var previous = new Vector3D(prior.RotationXDegrees, prior.RotationYDegrees, prior.RotationZDegrees);
        Vector3D Difference(double a, double b, double c) => new(
            Math.IEEERemainder(a - previous.X, 360),
            Math.IEEERemainder(b - previous.Y, 360),
            Math.IEEERemainder(c - previous.Z, 360));
        var first = Difference(x, y, z);
        var second = Difference(x + 180, 180 - y, z + 180);
        var result = previous + (first.Length <= second.Length ? first : second);
        return new(prior.Origin, result.X, result.Y, result.Z) { IntrinsicXyz = prior.IntrinsicXyz };
    }

    private static void RequireFinite(Vector3D value)
    {
        if (!double.IsFinite(value.X) || !double.IsFinite(value.Y) || !double.IsFinite(value.Z))
            throw new ArgumentException("请输入有效数值。");
    }
}
