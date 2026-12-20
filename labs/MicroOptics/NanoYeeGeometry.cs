namespace OpticalSystemDesign.MicroOptics;

// Coordinate and material queries for Meep-style Bloch subpixel averaging.
// Meep 1.25 grid_volume::dV, get_front_object and libctl 4.5.1 geom.c.
// References and native tensor replay: validation/rechecks/2026-12-20/micro-interfaces.
// The reference cell uses micrometres. Retain its integer Yee indices until
// the final multiply, including for the two corners of an averaging volume.
internal sealed class NanoYeeGeometry
{
    private readonly record struct Extent(double Point, double Centre, double Half)
    {
        internal static Extent At(double i, double step)
        {
            double p = i * step, lo = p - .5 * step, hi = p + .5 * step;
            return new(p, (lo + hi) * .5, (hi - lo) * .5);
        }

        internal double Corner(bool high) => high ? Centre + Half : Centre - Half;
    }

    // Air is 0, the substrate 1. Later geometry has higher precedence.
    private readonly record struct Solid(NanoMaterial? Material, bool Cylinder, double X, double Y, double Z,
        double HalfX, double HalfY, double HalfZ);
    private readonly record struct Hit(int Id, double ShiftX, double ShiftY);
    private readonly Solid[] _objects;
    private readonly double _pitchX, _pitchY, _dx, _dy, _dz, _origin, _nx, _ny;

    internal NanoYeeGeometry(NanoUnitCell cell, NanoMeshPlan mesh)
    {
        // Centre the patterned region on a whole grid plane. Keep the
        // substrate top on a vertex even for a non-integral layer height.
        _origin = Math.Round(.5 * cell.Interfaces[0] / mesh.Step);
        double offset = _origin * mesh.Step;
        _pitchX = cell.X / 1000;
        _pitchY = cell.Y / 1000;
        _dx = mesh.Dx / 1000;
        _dy = mesh.Dy / 1000;
        _dz = mesh.Step / 1000;
        _nx = cell.UniformX ? 0 : Math.Round(cell.X / mesh.Dx);
        _ny = cell.UniformY ? 0 : Math.Round(cell.Y / mesh.Dy);
        const double infinite = double.PositiveInfinity;
        _objects = new Solid[cell.Objects.Length + 2];
        _objects[1] = new(cell.Scene.BaseMaterial, false, 0, 0, (-.5 * cell.Scene.Thickness - offset) / 1000,
            infinite, infinite, cell.Scene.Thickness / 2000);
        for (int i = 0; i < cell.Objects.Length; ++i)
        {
            var o = cell.Objects[i];
            bool cylinder = o.Shape == NanoShape.Cylinder;
            _objects[i + 2] = new(o.Material, cylinder, o.X / 1000, o.Y / 1000, (o.Z - offset) / 1000,
                !cylinder && o.Width == cell.X ? infinite : o.SizeX / 2000,
                !cylinder && o.Length == cell.Y ? infinite : o.SizeY / 2000, o.Height / 2000);
        }
    }

    private Hit At(double x, double y, double z)
    {
        for (int i = _objects.Length - 1; i > 0; --i)
        {
            ref readonly var o = ref _objects[i];
            double w = z - o.Z;
            if (Math.Abs(w) > o.HalfZ) continue;
            double sx = double.IsInfinity(o.HalfX) ? 0 : Math.Round((x - o.X) / _pitchX) * _pitchX;
            double sy = double.IsInfinity(o.HalfY) ? 0 : Math.Round((y - o.Y) / _pitchY) * _pitchY;
            double u = x - sx - o.X, v = y - sy - o.Y;
            if (Math.Abs(u) > o.HalfX || Math.Abs(v) > o.HalfY) continue;
            if (!o.Cylinder || RadialSquared(u, v, w) <= o.HalfX * o.HalfX) return new(i, sx, sy);
        }
        return default;
    }

    private static double RadialSquared(double u, double v, double w) => (u * u + v * v + w * w) - w * w;

    // get_front_object identifies solids AND periodic images, not just
    // materials. A second foreground solid cannot share one interface normal.
    private bool TryGetInterface(Extent x, Extent y, Extent z, Hit centre, out Hit front, out NanoMaterial? behind)
    {
        front = centre;
        behind = _objects[centre.Id].Material;
        Hit? second = null;
        for (int i = 0; i < 8; i++)
        {
            var h = At(x.Corner((i & 4) == 0), y.Corner((i & 2) == 0), z.Corner((i & 1) == 0));
            if (h == centre || h == second) continue;
            if (second is not { } other ||
                (h.Id >= Math.Max(centre.Id, other.Id) && behind == _objects[other.Id].Material))
            {
                second = h;
                continue;
            }
            var background = centre.Id < other.Id ? centre : other;
            if (centre.Id == other.Id || _objects[h.Id].Material != _objects[background.Id].Material)
                return false;
        }
        if (second is not { } b || _objects[b.Id].Material == behind) return false;
        if (b.Id > centre.Id) front = b;
        else behind = _objects[b.Id].Material;
        return true;
    }

    internal double Average(double ix, double iy, double iz, int axis, Span<double> fill,
        out double xy, out NanoMaterial? material)
    {
        if (_nx > 0) ix -= _nx * Math.Floor((ix + .5 * _nx) / _nx);
        if (_ny > 0) iy -= _ny * Math.Floor((iy + .5 * _ny) / _ny);
        var x = Extent.At(ix, _dx);
        var y = Extent.At(iy, _dy);
        var z = Extent.At(iz - _origin, _dz);
        var centre = At(x.Centre, y.Centre, z.Centre);
        material = axis < 0 ? null : x.Point == x.Centre && y.Point == y.Centre && z.Point == z.Centre
            ? _objects[centre.Id].Material : _objects[At(x.Point, y.Point, z.Point).Id].Material;
        xy = 0;
        fill.Clear();
        if (!TryGetInterface(x, y, z, centre, out var front, out var behind))
        {
            if (behind is { } medium) fill[(int)medium] = 1;
            return 0;
        }
        ref readonly var o = ref _objects[front.Id];
        double u = x.Centre - front.ShiftX - o.X;
        double v = y.Centre - front.ShiftY - o.Y;
        double w = z.Centre - o.Z;
        double end = Math.Abs(w) - o.HalfZ;
        // A very narrow cylinder may contain the centre and no corners.
        // On its axis the side normal vanishes. Meep then uses the centre
        // material, unless the closest boundary is an end cap.
        if (o.Cylinder && u == 0 && v == 0 && end <= -o.HalfX)
        {
            if (_objects[centre.Id].Material is { } m) fill[(int)m] = 1;
            return 0;
        }
        double x0 = Math.Max(-o.HalfX, u - x.Half), x1 = Math.Min(o.HalfX, u + x.Half);
        double y0 = Math.Max(-o.HalfY, v - y.Half), y1 = Math.Min(o.HalfY, v + y.Half);
        double h = Math.Min(o.HalfZ, w + z.Half) - Math.Max(-o.HalfZ, w - z.Half);
        double f = 0;
        if (h > 0 && x1 > x0 && y1 > y0)
        {
            // Use the short-period direction for chords so rotating a rectangular
            // cell cannot switch the adaptive quadrature to the other direction.
            double area = !o.Cylinder ? (x1 - x0) * (y1 - y0) :
                _pitchX <= _pitchY ? CylinderArea(o.HalfX, x0, x1, y0, y1) :
                CylinderArea(o.HalfX, y0, y1, x0, x1);
            f = Math.Clamp(area * h / (8 * x.Half * y.Half * z.Half), 0, 1);
        }
        if (o.Material is { } foreground) fill[(int)foreground] = f;
        if (behind is { } back) fill[(int)back] = 1 - f;
        if (!o.Cylinder)
        {
            double a = Math.Abs(Math.Abs(u) - o.HalfX), b = Math.Abs(Math.Abs(v) - o.HalfY);
            int nearest = a < b && a < Math.Abs(end) ? 0 : b < Math.Abs(end) ? 1 : 2;
            return axis == nearest ? 1 : 0;
        }
        double radial = Math.Sqrt(Math.Abs(RadialSquared(u, v, w)));
        double rr = u * u + v * v;
        if (end > 0 || Math.Abs(end) < Math.Abs(radial - o.HalfX) || rr == 0) return axis == 2 ? 1 : 0;
        xy = u * v / rr;
        return axis == 0 ? u * u / rr : axis == 1 ? v * v / rr : 0;
    }

    private readonly record struct Interval(double Mid, double Half, double Value, double Error);

    // libctl 4.5.1 overlap_with_object integrates X chords over (Y,Z).
    // For a vertical cylinder clipped in Z all 17 Genz-Malik nodes reduce
    // to seven distinct Y ordinates. Combine the weights of equal chords.
    private static double CylinderArea(double r, double x0, double x1, double y0, double y1)
    {
        double Chord(double y)
        {
            double half = Math.Sqrt(Math.Max(0, r * r - y * y));
            return Math.Max(0, Math.Min(half, x1) - Math.Max(-half, x0));
        }
        Interval Estimate(double mid, double half)
        {
            double c = Chord(mid);
            double a = half * Math.Sqrt(9d / 70), b = half * Math.Sqrt(.9), d = half * Math.Sqrt(9d / 19);
            double p = Chord(mid - a) + Chord(mid + a);
            double q = Chord(mid - b) + Chord(mid + b);
            double t = Chord(mid - d) + Chord(mid + d);
            double high = half * (8208 * c + 5880 * p + 2840 * q + 6859 * t) / 19683;
            double low = half * (-342 * c + 735 * p + 165 * q) / 729;
            return new(mid, half, high, Math.Abs(high - low));
        }
        // Count the original 17 samples per region against Meep's budget.
        const double tolerance = 1e-4;
        const int cost = 17, maxEvaluations = 100000;
        var first = Estimate(.5 * (y0 + y1), .5 * (y1 - y0));
        double value = first.Value, error = first.Error;
        if (error <= tolerance * value) return value;
        var intervals = new PriorityQueue<Interval, double>();
        intervals.Enqueue(first, -error);
        for (int count = cost; count + 2 * cost <= maxEvaluations && error > tolerance * value; count += 2 * cost)
        {
            var old = intervals.Dequeue();
            double half = old.Half * .5;
            var left = Estimate(old.Mid - half, half);
            var right = Estimate(old.Mid + half, half);
            intervals.Enqueue(left, -left.Error);
            intervals.Enqueue(right, -right.Error);
            value += left.Value + right.Value - old.Value;
            error += left.Error + right.Error - old.Error;
        }
        return value;
    }
}
