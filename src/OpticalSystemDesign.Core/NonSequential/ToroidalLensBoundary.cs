using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

internal sealed class ToroidalLensBoundary(StandardLensParameters lens)
{
    internal readonly ToroidalGeometry Front = new(lens.FrontRadiusMillimeters, lens.Toroid!.FrontRotationRadius, lens.FrontConic);
    internal readonly ToroidalGeometry Back = new(lens.BackRadiusMillimeters, lens.Toroid!.BackRotationRadius, lens.BackConic);
    internal readonly double Y = lens.SemiDiameterMillimeters;
    internal readonly double X = lens.Toroid!.XHalfWidth == 0 ? lens.SemiDiameterMillimeters : Math.Abs(lens.Toroid.XHalfWidth);
    internal readonly bool Rectangular = lens.Toroid!.XHalfWidth > 0;
    internal bool Contains(Vector3D p) => Rectangular
        ? Math.Abs(p.X) <= X && Math.Abs(p.Y) <= Y : p.X * p.X / (X * X) + p.Y * p.Y / (Y * Y) <= 1;

    internal static (double X, double Y, double MinZ, double MaxZ) Bounds(StandardLensParameters lens)
    {
        var b = new ToroidalLensBoundary(lens);
        // Each supported conic meridian and its circular sweep is monotone in
        // |y| and |x| on the vertex branch. Its extrema lie at rectangle corners or axes.
        double min = 0, max = lens.CenterThicknessMillimeters;
        foreach (var x in new[] { 0d, b.X })
            foreach (var y in new[] { 0d, b.Y })
            {
                var front = b.Front.Sag(x, y);
                var back = lens.CenterThicknessMillimeters + b.Back.Sag(x, y);
                if (!double.IsFinite(front) || !double.IsFinite(back) || front >= back)
                    throw new InvalidDataException("环面透镜边界超出定义域或前后表面相交。");
                min = Math.Min(min, front); max = Math.Max(max, back);
            }
        return (b.X, b.Y, min, max);
    }

    internal static Vector3D[][] Faces(StandardLensParameters lens)
    {
        var b = new ToroidalLensBoundary(lens);
        const int azimuths = 64, rings = 8;
        var faces = new List<Vector3D[]>();
        Vector3D Point(int angle, int ring, bool rear)
        {
            var a = 2 * Math.PI * (angle % azimuths) / azimuths;
            double x = Math.Cos(a), y = Math.Sin(a);
            var radial = (double)ring / rings;
            if (b.Rectangular) radial /= Math.Max(Math.Abs(x), Math.Abs(y));
            x *= b.X * radial; y *= b.Y * radial;
            return new(x, y, rear ? lens.CenterThicknessMillimeters + b.Back.Sag(x, y) : b.Front.Sag(x, y));
        }
        for (var i = 0; i < azimuths; i++)
        {
            foreach (var rear in new[] { false, true })
                for (var j = 0; j < rings; j++)
                {
                    var face = new[] { Point(i, j, rear), Point(i, j + 1, rear), Point(i + 1, j + 1, rear), Point(i + 1, j, rear) }.Distinct().ToArray();
                    faces.Add(rear ? face : face.Reverse().ToArray());
                }
            faces.Add([Point(i, rings, false), Point(i + 1, rings, false), Point(i + 1, rings, true), Point(i, rings, true)]);
        }
        return faces.ToArray();
    }
}

public sealed partial class NonSequentialDocumentTracer
{
    private static LocalHit? IntersectToroidalLens(Vector3D origin, Vector3D direction, StandardLensParameters lens)
    {
        var boundary = new ToroidalLensBoundary(lens);
        var best = double.PositiveInfinity;
        LocalHit? result = null;
        void Accept(double t, Vector3D normal, int face)
        {
            if (!(t > OriginOffset && t < best)) return;
            best = t;
            result = new(origin + t * direction, normal, face, Dot(direction, normal) < 0, true);
        }
        void Cap(ToroidalGeometry cap, double offset, bool front)
        {
            var hit = cap.DistanceToIntersection(origin - new Vector3D(0, 0, offset), direction);
            if (!hit.IsHit || !boundary.Contains(hit.Point)) return;
            var normal = hit.Normal;
            if (front == (normal.Z > 0)) normal = -normal;
            Accept(hit.Distance, normal, front ? 1 : 2);
        }
        void Wall(double t)
        {
            if (!(t > OriginOffset && t < best)) return;
            var p = origin + t * direction;
            if (p.Z < boundary.Front.Sag(p.X, p.Y) || p.Z > lens.CenterThicknessMillimeters + boundary.Back.Sag(p.X, p.Y)) return;
            if (boundary.Rectangular)
            {
                if (Math.Abs(p.X) > boundary.X + OriginOffset || Math.Abs(p.Y) > boundary.Y + OriginOffset) return;
                var normal = Math.Abs(Math.Abs(p.X) - boundary.X) < Math.Abs(Math.Abs(p.Y) - boundary.Y)
                    ? new Vector3D(Math.Sign(p.X), 0, 0) : new Vector3D(0, Math.Sign(p.Y), 0);
                Accept(t, normal, 3);
            }
            else Accept(t, Normalize(new(p.X / (boundary.X * boundary.X), p.Y / (boundary.Y * boundary.Y), 0)), 3);
        }
        Cap(boundary.Front, 0, true); Cap(boundary.Back, lens.CenterThicknessMillimeters, false);
        if (boundary.Rectangular)
        {
            if (direction.X != 0) { Wall((boundary.X - origin.X) / direction.X); Wall((-boundary.X - origin.X) / direction.X); }
            if (direction.Y != 0) { Wall((boundary.Y - origin.Y) / direction.Y); Wall((-boundary.Y - origin.Y) / direction.Y); }
        }
        else
        {
            var x = origin.X / boundary.X; var y = origin.Y / boundary.Y;
            var u = direction.X / boundary.X; var v = direction.Y / boundary.Y;
            foreach (var t in Quadratic(u * u + v * v, 2 * (x * u + y * v), x * x + y * y - 1)) Wall(t);
        }
        return result;
    }
}
