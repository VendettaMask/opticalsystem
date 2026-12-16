using Avalonia;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Controls;

public sealed class OpticSceneObjectPickedEventArgs(int number, bool toggle) : EventArgs
{
    public int Number { get; } = number;
    public bool Toggle { get; } = toggle;
}

public sealed partial class OpticSceneControl
{
    private readonly List<(int Number, Point[] Points)> _objectPickFaces = [];
    private Point _objectPress;
    private bool _objectDrag;
    private Scene3Dto? _objectFitScene;
    private Size _objectFitSize;
    private double _objectFitStretch;
    private double _objectFitScale;
    private bool _objectFitIncludesRays;
    /// <summary>Object-workspace fitting; ordinary optical drawing geometry is unchanged.</summary>
    public bool FitObjectBounds { get; set; }
    /// <summary>Include visible traced paths in an object-workspace fit; ordinary optical drawings retain their policy.</summary>
    public bool IncludeRayPathsInObjectFit { get; set; }
    public IReadOnlySet<int> HighlightedObjectNumbers { get; set; } = new HashSet<int>();
    public event EventHandler<OpticSceneObjectPickedEventArgs>? ObjectPicked;
    internal event Action<int>? ObjectContextRequested;
    public void ClearObjectPicking() { _objectPickFaces.Clear(); _meshPickingFrames.Clear(); }

    private void EnsureObjectPickFaces()
    {
        if (!_meshPickDirty || _meshPickingFrames.Count == 0) return;
        _meshPickDirty = false; _objectPickFaces.Clear();
        foreach (var (mesh, frame) in _meshPickingFrames)
            foreach (var face in mesh.PickFaces.OrderByDescending(f => f.Points.Average(p =>
                         System.Numerics.Vector3.Transform(p, frame.Transform).Z)))
                _objectPickFaces.Add((face.Number, face.Points.Select(p => SceneMeshMath.Project(p, frame)).ToArray()));
    }
    internal Rect? ObjectPickingBounds
    {
        get
        {
            EnsureObjectPickFaces();
            var points = _objectPickFaces.SelectMany(f => f.Points).ToArray();
            return points.Length == 0 ? null : new Rect(new Point(points.Min(p => p.X), points.Min(p => p.Y)),
                new Point(points.Max(p => p.X), points.Max(p => p.Y)));
        }
    }

    public bool FocusObjects(IReadOnlySet<int> numbers)
    {
        EnsureObjectPickFaces();
        var points = _objectPickFaces.Where(f => numbers.Contains(f.Number)).SelectMany(f => f.Points).ToArray();
        if (points.Length == 0) return false;
        var center = new Point((points.Min(p => p.X) + points.Max(p => p.X)) / 2, (points.Min(p => p.Y) + points.Max(p => p.Y)) / 2);
        _viewport.PanBy(new Vector(Bounds.Width / 2 - center.X, Bounds.Height / 2 - center.Y));
        InvalidateVisual(); return true;
    }
    internal Point? ObjectPickPoint(int number)
    {
        EnsureObjectPickFaces();
        return _objectPickFaces.LastOrDefault(f => f.Number == number).Points is { Length: > 0 } points
            ? new Point(points.Average(p => p.X), points.Average(p => p.Y)) : null;
    }

    internal int? PickObjectAt(Point point, bool toggle = false)
    {
        var number = ObjectNumberAt(point);
        if (number is { } found) ObjectPicked?.Invoke(this, new(found, toggle));
        return number;
    }

    private int? ObjectNumberAt(Point point)
    {
        if (_meshPickingFrames.Count > 0)
        {
            var closest = float.PositiveInfinity; int? number = null;
            foreach (var (mesh, frame) in _meshPickingFrames)
            {
                if (!System.Numerics.Matrix4x4.Invert(frame.Transform, out var inverse)) continue;
                var x = (float)(point.X * 2 / frame.Size.Width - 1);
                var y = (float)(1 - point.Y * 2 / frame.Size.Height);
                var origin = System.Numerics.Vector3.Transform(new(x, y, -1), inverse);
                var direction = System.Numerics.Vector3.Transform(new(x, y, 1), inverse) - origin;
                foreach (var face in mesh.PickFaces)
                    for (var i = 0; i < face.Triangles.Length; i += 3)
                    {
                        var a = face.Points[face.Triangles[i]];
                        var e1 = face.Points[face.Triangles[i + 1]] - a;
                        var e2 = face.Points[face.Triangles[i + 2]] - a;
                        var h = System.Numerics.Vector3.Cross(direction, e2);
                        var det = System.Numerics.Vector3.Dot(e1, h);
                        if (Math.Abs(det) < 1e-15f) continue;
                        var s = origin - a;
                        var u = System.Numerics.Vector3.Dot(s, h) / det;
                        if (u < 0 || u > 1) continue;
                        var q = System.Numerics.Vector3.Cross(s, e1);
                        var v = System.Numerics.Vector3.Dot(direction, q) / det;
                        if (v < 0 || u + v > 1) continue;
                        var t = System.Numerics.Vector3.Dot(e2, q) / det;
                        if (t < 0 || t > 1 || t >= closest) continue;
                        closest = t; number = face.Number;
                    }
            }
            return number;
        }
        EnsureObjectPickFaces();
        foreach (var face in _objectPickFaces.AsEnumerable().Reverse())
        {
            var inside = false; var points = face.Points;
            for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
                if ((points[i].Y > point.Y) != (points[j].Y > point.Y)
                    && point.X < (points[j].X - points[i].X) * (point.Y - points[i].Y) / (points[j].Y - points[i].Y) + points[i].X)
                    inside = !inside;
            if (!inside) continue;
            return face.Number;
        }
        return null;
    }
}
