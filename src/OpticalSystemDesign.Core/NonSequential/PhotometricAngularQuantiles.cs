using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Two-coordinate Sobol transform for a type-A measured angular grid.</summary>
internal sealed class PhotometricAngularQuantiles
{
    private readonly double[] _horizontal, _vertical;
    private readonly Integral _marginal;
    private readonly Integral[] _conditional;

    internal PhotometricAngularQuantiles(double[] horizontal, double[] vertical, double[] intensity, double maximum)
    {
        _horizontal = horizontal;
        _vertical = vertical;
        _conditional = new Integral[horizontal.Length];
        var weight = new double[horizontal.Length];
        var density = new double[vertical.Length];
        for (var h = 0; h < horizontal.Length; h++)
        {
            // Type A elevation is measured from the horizon. Its solid angle
            // is cos(elevation) d(elevation) d(azimuth). A common intensity
            // multiplier cancels because the object specifies total watts.
            for (var v = 0; v < vertical.Length; v++)
                density[v] = intensity[h * vertical.Length + v] / maximum * Math.Cos(vertical[v]);
            _conditional[h] = new Integral(vertical, density);
            weight[h] = _conditional[h].Mass[^1];
        }
        _marginal = new Integral(horizontal, weight);
    }

    internal Vector3D Direction(double u, double v)
    {
        // A 0..90 degree table represents two reflected halves. Fold the
        // first variate, preserving a full conditional variate on either side.
        var mirror = _horizontal[0] == 0;
        var (h, azimuth) = Quantile(_horizontal, _marginal, _marginal, 0, mirror ? Math.Abs(2 * u - 1) : u);
        var left = azimuth - _horizontal[h];
        var right = _horizontal[h + 1] - azimuth;
        var near = _conditional[left <= right ? h : h + 1];
        var far = _conditional[left <= right ? h + 1 : h];
        var fraction = Math.Min(left, right) / (_horizontal[h + 1] - _horizontal[h]);
        // Interpolate unnormalized cumulative intensities. Normalizing each
        // column before mixing would overweight the dimmer meridian.
        var sine = Math.Sin(.5 * Math.PI * fraction);
        var blend = left == right ? .5 : sine * sine;
        // At an exactly dark endpoint take the one-sided limit: only
        // the opposite nonzero meridian defines the conditional law.
        if (near.Mass[^1] == 0) blend = 1;
        if (far.Mass[^1] == 0) blend = 0;
        var (_, elevation) = Quantile(_vertical, near, far, blend, v);
        if (mirror && u < .5) azimuth = -azimuth;
        var (sv, cv) = Math.SinCos(elevation);
        var (sh, ch) = Math.SinCos(azimuth);
        return new Vector3D(sh * cv, sv, ch * cv);
    }

    private static (int Index, double Angle) Quantile(double[] axis, Integral a, Integral b, double t, double u)
    {
        double Blend(double x, double y) => (1 - t) * x + t * y;
        double Mass(int i) => Blend(a.Mass[i], b.Mass[i]);
        int lo = 0, hi = axis.Length - 1;
        var total = Mass(hi);
        var target = Math.Min(u * total, Math.BitDecrement(total));
        // Select a nonempty measured interval *before* inverting its spline.
        // Unrestricted cubic roots can leak into an adjacent zero-intensity
        // plateau. Ties go to the next interval of strictly positive mass.
        while (hi - lo > 1)
        {
            var mid = (hi + lo) / 2;
            if (Mass(mid) <= target) lo = mid; else hi = mid;
        }
        var delta = axis[hi] - axis[lo];
        var first = Mass(lo);
        if (target == first) return (lo, axis[lo]);
        var last = Mass(hi);
        var p = Blend(a.Second[lo], b.Second[lo]) * (delta * delta / 6);
        var q = Blend(a.Second[hi], b.Second[hi]) * (delta * delta / 6);
        // A bounded lower/upper search is monotone in the requested mass
        // even when the unrestricted natural cubic overshoots a knot.
        double left = 0, right = 1;
        for (var i = 0; i < 54; i++)
        {
            var r = (left + right) * .5;
            var l = 1 - r;
            var mass = l * first + r * last + l * (l * l - 1) * p + r * (r * r - 1) * q;
            if (mass < target) left = r; else right = r;
        }
        return (lo, axis[lo] + delta * ((left + right) * .5));
    }

    private sealed class Integral
    {
        public readonly double[] Mass, Second;

        public Integral(double[] axis, double[] density)
        {
            Mass = new double[axis.Length];
            Second = new double[axis.Length];
            for (var i = 1; i < axis.Length; i++)
                Mass[i] = Mass[i - 1] + .5 * (axis[i] - axis[i - 1]) * (density[i - 1] + density[i]);
            // Tridiagonal solve for second derivatives of the cumulative
            // curve with zero endpoint curvature, allowing nonuniform knots.
            var upper = new double[axis.Length];
            for (var i = 1; i < axis.Length - 1; i++)
            {
                var left = axis[i] - axis[i - 1];
                var right = axis[i + 1] - axis[i];
                var diagonal = 2 * (left + right) - left * upper[i - 1];
                var slopes = (Mass[i + 1] - Mass[i]) / right - (Mass[i] - Mass[i - 1]) / left;
                upper[i] = right / diagonal;
                Second[i] = (6 * slopes - left * Second[i - 1]) / diagonal;
            }
            for (var i = axis.Length - 2; i > 0; i--)
                Second[i] -= upper[i] * Second[i + 1];
        }
    }
}
