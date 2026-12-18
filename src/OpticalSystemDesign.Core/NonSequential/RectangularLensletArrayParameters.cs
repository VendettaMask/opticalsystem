using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>A contiguous rectangular array with conic front/back caps and one homogeneous medium.</summary>
public sealed record RectangularLensletArrayParameters(double HalfWidthX = 2, double HalfWidthY = 2,
    double Thickness = 4, double FrontRadius = 20, double FrontConic = 0,
    double BackRadius = 0, double BackConic = 0, int CountX = 1, int CountY = 1,
    string Material = "BK7") : NonSequentialObjectParameters
{
    [JsonIgnore] internal double Width => HalfWidthX * CountX;
    [JsonIgnore] internal double Height => HalfWidthY * CountY;
    internal StandardGeometry Front() => new(FrontRadius, FrontConic);
    internal StandardGeometry Back() => new(BackRadius, BackConic);
    internal (double X, double Y, double MinZ, double MaxZ) Bounds()
    {
        var f = Front().Sag(HalfWidthX, HalfWidthY); var b = Thickness + Back().Sag(HalfWidthX, HalfWidthY);
        return (Width, Height, Math.Min(0, f), Math.Max(Thickness, b));
    }
    internal void Validate()
    {
        if (new[] { HalfWidthX, HalfWidthY, Thickness, FrontRadius, FrontConic, BackRadius, BackConic, Width, Height }.Any(v => !double.IsFinite(v))
            || HalfWidthX <= 0 || HalfWidthY <= 0 || Thickness <= 0 || CountX < 1 || CountY < 1 || (long)CountX * CountY > 1000 || string.IsNullOrWhiteSpace(Material))
            throw new InvalidDataException("矩形微透镜阵列需要有限的正尺寸、材料和 1 到 1000 个单元。");
        // A complete circumscribed disk certifies every rectangular cell, including its corners.
        var radius = Math.Sqrt(HalfWidthX * HalfWidthX + HalfWidthY * HalfWidthY);
        StandardLensBoundary.Validate(new(FrontRadius, BackRadius, FrontConic, BackConic, Thickness, radius, Material));
        if (Waveplate is not null || Grating is not null || GaussianScattering is not null || LambertianSettings is not null || BulkScatter is not null)
            throw new NotSupportedException("矩形微透镜阵列的相位和散射组合尚未接通。");
        if (IdealCoatings?.Faces.Any(f => f.FaceNumber is < 1 or > 3) == true)
            throw new InvalidDataException("矩形微透镜阵列膜层需要前面、后面或外侧面号。");
    }
    internal (double X, double Y) Cell(int i, int j) => ((2 * i + 1 - CountX) * HalfWidthX, (2 * j + 1 - CountY) * HalfWidthY);
    internal (double X, double Y) At(double x, double y)
    {
        var i = Math.Clamp((int)Math.Floor((x + Width) / (2 * HalfWidthX)), 0, CountX - 1);
        var j = Math.Clamp((int)Math.Floor((y + Height) / (2 * HalfWidthY)), 0, CountY - 1);
        return Cell(i, j);
    }
    internal Vector3D[][] Faces()
    {
        const int n = 8; var faces = new List<Vector3D[]>(); var front = Front(); var back = Back();
        for (var j = 0; j < CountY; j++) for (var i = 0; i < CountX; i++)
        {
            var c = Cell(i, j);
            Vector3D P(int a, int b, bool rear)
            { var x = HalfWidthX * (2d * a / n - 1); var y = HalfWidthY * (2d * b / n - 1); return new(c.X + x, c.Y + y, (rear ? Thickness : 0) + (rear ? back : front).Sag(x, y)); }
            for (var b = 0; b < n; b++) for (var a = 0; a < n; a++) foreach (var rear in new[] { false, true })
                faces.Add([P(a, b, rear), P(a + 1, b, rear), P(a + 1, b + 1, rear), P(a, b + 1, rear)]);
            // Internal cell walls are not medium boundaries. Only the exterior closes the array.
            for (var k = 0; k < n; k++)
            {
                if (i == 0) faces.Add([P(0, k, false), P(0, k + 1, false), P(0, k + 1, true), P(0, k, true)]);
                if (i == CountX - 1) faces.Add([P(n, k, false), P(n, k + 1, false), P(n, k + 1, true), P(n, k, true)]);
                if (j == 0) faces.Add([P(k, 0, false), P(k + 1, 0, false), P(k + 1, 0, true), P(k, 0, true)]);
                if (j == CountY - 1) faces.Add([P(k, n, false), P(k + 1, n, false), P(k + 1, n, true), P(k, n, true)]);
            }
        }
        return faces.ToArray();
    }
}

public sealed partial class NonSequentialDocumentTracer
{
    private static LocalHit? IntersectRectangularLenslets(Vector3D origin, Vector3D direction, RectangularLensletArrayParameters p)
    {
        var best = double.PositiveInfinity; LocalHit? result = null; var front = p.Front(); var back = p.Back(); var bounds = p.Bounds();
        // Clip to the Z extent before selecting candidate cells. This changes no surface or ray.
        var near = OriginOffset; var far = double.PositiveInfinity;
        bool Clip(double o, double d, double lo, double hi)
        { if (d == 0) return o >= lo && o <= hi; var a = (lo - o) / d; var b = (hi - o) / d; near = Math.Max(near, Math.Min(a, b)); far = Math.Min(far, Math.Max(a, b)); return near <= far; }
        if (!Clip(origin.X, direction.X, -p.Width, p.Width) || !Clip(origin.Y, direction.Y, -p.Height, p.Height)
            || !Clip(origin.Z, direction.Z, bounds.MinZ, bounds.MaxZ) || !double.IsFinite(far)) return null;
        var a = origin + near * direction; var b = origin + far * direction;
        int Index(double x, double half, double extent, int count) => Math.Clamp((int)Math.Floor((x + extent) / (2 * half)), 0, count - 1);
        var ix0 = Index(Math.Min(a.X, b.X) - 1e-9, p.HalfWidthX, p.Width, p.CountX); var ix1 = Index(Math.Max(a.X, b.X) + 1e-9, p.HalfWidthX, p.Width, p.CountX);
        var iy0 = Index(Math.Min(a.Y, b.Y) - 1e-9, p.HalfWidthY, p.Height, p.CountY); var iy1 = Index(Math.Max(a.Y, b.Y) + 1e-9, p.HalfWidthY, p.Height, p.CountY);
        for (var j = iy0; j <= iy1; j++) for (var i = ix0; i <= ix1; i++)
        {
            Services.ComputationCancellation.ThrowIfCancellationRequested(); var cell = p.Cell(i, j);
            Cap(front, 0, cell.X, cell.Y, true, 1); Cap(back, p.Thickness, cell.X, cell.Y, false, 2);
        }
        foreach (var sign in new[] { -1, 1 }) { Side(true, sign); Side(false, sign); }
        return result;
        void Set(double t, Vector3D point, Vector3D normal, int face)
        {
            if (t <= OriginOffset || t >= best || !double.IsFinite(t)) return;
            best = t; result = new(point, normal, face, Dot(direction, normal) < 0, true);
        }
        void Cap(StandardGeometry geometry, double z, double cx, double cy, bool isFront, int face)
        {
            var o = origin - new Vector3D(cx, cy, z);
            // Both roots are needed for rays inside or nearly tangent to a conic cap.
            var c = geometry.Radius == 0 ? 0 : 1 / geometry.Radius; var k = 1 + geometry.Conic;
            var roots = c == 0 ? (direction.Z == 0 ? [] : new[] { -o.Z / direction.Z }) : CylindricalRoots(
                c * (direction.X * direction.X + direction.Y * direction.Y + k * direction.Z * direction.Z),
                2 * (c * (o.X * direction.X + o.Y * direction.Y + k * o.Z * direction.Z) - direction.Z), c * (o.X * o.X + o.Y * o.Y + k * o.Z * o.Z) - 2 * o.Z);
            foreach (var t in roots)
            {
                if (t <= OriginOffset || t >= best || !double.IsFinite(t)) continue;
                var h = o + t * direction;
                if (Math.Abs(h.X) > p.HalfWidthX + 1e-10 || Math.Abs(h.Y) > p.HalfWidthY + 1e-10
                    || Math.Abs(h.Z - geometry.Sag(h.X, h.Y)) > 1e-8) continue;
                var normal = Normalize(new Vector3D(-c * h.X, -c * h.Y, 1 - k * c * h.Z));
                if (isFront) normal = -normal;
                Set(t, origin + t * direction, normal, face);
            }
        }
        void Side(bool x, int sign)
        {
            var d = x ? direction.X : direction.Y; if (d == 0) return;
            var t = (sign * (x ? p.Width : p.Height) - (x ? origin.X : origin.Y)) / d;
            if (t <= OriginOffset || t >= best) return; var h = origin + t * direction;
            if (Math.Abs(h.X) > p.Width + 1e-10 || Math.Abs(h.Y) > p.Height + 1e-10) return;
            var c = p.At(h.X, h.Y); var z0 = front.Sag(h.X - c.X, h.Y - c.Y); var z1 = p.Thickness + back.Sag(h.X - c.X, h.Y - c.Y);
            if (h.Z < z0 - 1e-10 || h.Z > z1 + 1e-10) return;
            Set(t, h, x ? new(sign, 0, 0) : new(0, sign, 0), 3);
        }
    }
}
