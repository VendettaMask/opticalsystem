using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.Geometries;

/// <summary>Rotational cap, optionally terminated by a plano annulus at its edge sag.</summary>
public sealed class RadialProfile
{
    private readonly RotationalSurfaceDomain _domain;
    internal RotationalSurfaceDomain Domain => _domain;
    public double Vertex { get; }
    public double CapRadius => _domain.ApertureRadius;
    public double Radius { get; }

    public RadialProfile(IGeometry geometry, double vertex, double capRadius, double radius)
    {
        if (!double.IsFinite(vertex) || !(capRadius > 0 && capRadius <= radius && double.IsFinite(radius)))
            throw new ArgumentOutOfRangeException(nameof(capRadius));
        Vertex = vertex;
        Radius = radius;
        _domain = new(geometry, capRadius);
    }

    public double Z(double r)
    {
        if (!(r >= 0 && r <= Radius)) throw new ArgumentOutOfRangeException(nameof(r));
        return Vertex + _domain.Geometry.Sag(Math.Min(r, CapRadius), 0);
    }

    public (double Low, double High) Bounds(double from, double to)
    {
        if (!(from >= 0 && from <= to && to <= Radius)) throw new ArgumentOutOfRangeException(nameof(to));
        var b = _domain.Bound(Math.Min(from, CapRadius), Math.Min(to, CapRadius));
        return (Vertex + b.Low, Vertex + b.High);
    }

    // Interval subdivision also tests the interior of menisci and aspheres.
    // An unresolved interval fails closed, even if all sampled heights look valid.
    public bool Clears(RadialProfile next, double gap = 1e-8)
    {
        if (!(gap >= 0 && double.IsFinite(gap))) throw new ArgumentOutOfRangeException(nameof(gap));
        double r = Math.Min(Radius, next.Radius);
        int budget = 16384;
        return Check(0, r, 0);
        bool Check(double lo, double hi, int depth)
        {
            if ((budget & 127) == 0) ComputationCancellation.ThrowIfCancellationRequested();
            if (--budget < 0 || depth > 32) return false;
            var a = Bounds(lo, hi);
            var b = next.Bounds(lo, hi);
            if (b.Low - a.High >= gap) return true;
            double mid = (lo + hi) / 2;
            if (next.Z(lo) - Z(lo) < gap || next.Z(mid) - Z(mid) < gap || next.Z(hi) - Z(hi) < gap) return false;
            return Check(lo, mid, depth + 1) && Check(mid, hi, depth + 1);
        }
    }
}
