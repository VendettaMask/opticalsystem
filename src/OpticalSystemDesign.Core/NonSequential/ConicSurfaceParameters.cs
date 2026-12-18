using System.Text.Json.Serialization;
using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed record NscApertureVertex(double X, double Y);

/// <summary>A single conic sheet, bounded by an ellipse, an elliptical annulus or a polygon.</summary>
public sealed record ConicSurfaceParameters(
    double Radius = 0, double Conic = 0, double OuterX = 5, double OuterY = 5,
    double InnerX = 0, double InnerY = 0, NonSequentialSurfaceBehavior Behavior = NonSequentialSurfaceBehavior.Reflective,
    IReadOnlyList<NscApertureVertex>? Polygon = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool FarRim = false) : NonSequentialObjectParameters
{
    private IReadOnlyList<NscApertureVertex>? _polygon = Copy(Polygon);
    public IReadOnlyList<NscApertureVertex>? Polygon { get => _polygon; init => _polygon = Copy(value); }
    private static IReadOnlyList<NscApertureVertex>? Copy(IReadOnlyList<NscApertureVertex>? vertices) =>
        vertices is null ? null : Array.AsReadOnly(vertices.ToArray());

    [JsonIgnore] internal RotationalSurfaceEquation Geometry => new() { Kind = 1, Radius = Radius, Conic = Conic };
    [JsonIgnore] internal double EdgeSag => FarRim ? 2 * Radius / (1 + Conic) - Geometry.Sag(OuterX, 0) : Geometry.Sag(Math.Max(OuterX, OuterY), 0);
    [JsonIgnore] internal double Equator => Math.Abs(Radius) / Math.Sqrt(1 + Conic);

    internal void Validate()
    {
        if (!double.IsFinite(Radius) || !double.IsFinite(Conic) || !double.IsFinite(OuterX) || !double.IsFinite(OuterY)
            || !double.IsFinite(InnerX) || !double.IsFinite(InnerY) || OuterX <= 0 || OuterY <= 0
            || InnerX < 0 || InnerY < 0 || InnerX >= OuterX || InnerY >= OuterY || (InnerX == 0) != (InnerY == 0)
            || FarRim && (Radius == 0 || Conic <= -1 || OuterX != OuterY || Polygon != null || OuterX > Equator)
            || !Enum.IsDefined(Behavior) || !double.IsFinite(EdgeSag))
            throw new InvalidDataException("曲面口径或曲率无效。");
        if (Polygon is { } p && (p.Count is < 3 or > 256 || InnerX != 0 || p.Any(v => v is null ||
            !double.IsFinite(v.X) || !double.IsFinite(v.Y) || Ellipse(v.X, v.Y, OuterX, OuterY) > 1 + 1e-9)))
            throw new InvalidDataException("多边形口径超出曲面范围。");
    }

    private static double Ellipse(double x, double y, double a, double b) => (x / a) * (x / a) + (y / b) * (y / b);

    internal bool Includes(double x, double y)
    {
        if (Ellipse(x, y, OuterX, OuterY) > 1 + 1e-12 || InnerX > 0 && Ellipse(x, y, InnerX, InnerY) < 1) return false;
        if (Polygon is not { } p) return true;
        var inside = false;
        var previous = p[^1];
        foreach (var current in p)
        {
            if ((current.Y > y) != (previous.Y > y) &&
                x < current.X + (y - current.Y) * (previous.X - current.X) / (previous.Y - current.Y))
                inside = !inside;
            previous = current;
        }
        return inside;
    }
}
