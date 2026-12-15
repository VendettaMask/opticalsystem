using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.Materials;

/// <summary>Immutable rectangular grid with explicit interface queries and a continuous natural-spline volume field.</summary>
public sealed class GridGradientIndexProfile : ISpatialRefractiveIndex
{
    private readonly object _cacheGate = new();
    private readonly bool _wavelengthIndependent;
    // Publish complete immutable wavelength tables. Rays can share the spline
    // and its lazy derivatives without taking a monitor at every RK stage.
    private (double Wave, SplineField Field)[] _fields = [];
    public GridGradientIndexProfile(int nx, int ny, int nz, Vector3D origin, Vector3D spacing,
        IReadOnlyList<double> values, string sourceName = "", string sourceSha256 = "")
    {
        if (nx is < 6 or > 128 || ny is < 6 or > 128 || nz is < 6 or > 128 || (long)nx * ny * nz > 80_000
            || values.Count != (long)nx * ny * nz * 11) throw new ArgumentException("Grid GRIN requires complete bounded 6+ point axes and eleven values per node.");
        if (!SpatialIndexValidation.Finite(origin) || !SpatialIndexValidation.Finite(spacing)
            || spacing.X <= 0 || spacing.Y <= 0 || spacing.Z <= 0 || values.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("Grid coordinates, spacing and coefficients must be finite.");
        if (values.Where((_, i) => i % 11 >= 7).Any(v => v != 0)) throw new NotSupportedException("Schott grid coefficients beyond C6 are undefined.");
        Nx = nx; Ny = ny; Nz = nz; Origin = origin; Spacing = spacing;
        Values = Array.AsReadOnly(values.ToArray()); SourceName = sourceName; SourceSha256 = sourceSha256;
        // n0 and C1 may vary with position. Only C2 through C6 multiply
        // wavelength-dependent powers, and even one nonzero node matters.
        _wavelengthIndependent = true;
        for (var offset = 0; offset < Values.Count && _wavelengthIndependent; offset += 11)
            for (var c = 2; c <= 6; c++)
                if (Values[offset + c] != 0) { _wavelengthIndependent = false; break; }
    }
    public int Nx { get; }
    public int Ny { get; }
    public int Nz { get; }
    public Vector3D Origin { get; }
    public Vector3D Spacing { get; }
    // Node order: X outermost, Z innermost; n0, C1..C10 at each node.
    public IReadOnlyList<double> Values { get; }
    public string SourceName { get; }
    public string SourceSha256 { get; }
    public string Formula => "Schott";
    private SplineField Field(double wavelength)
    {
        if (!double.IsFinite(wavelength) || wavelength <= 0) throw new ArgumentOutOfRangeException(nameof(wavelength));
        foreach (var item in Volatile.Read(ref _fields))
            if (item.Wave == wavelength) return item.Field;
        lock (_cacheGate)
        {
            foreach (var item in _fields)
                if (item.Wave == wavelength) return item.Field;
            var lambda2 = wavelength * wavelength * 1e-6;
            ReadOnlySpan<double> powers = [1d, lambda2, 1 / lambda2, 1 / (lambda2 * lambda2), 1 / Math.Pow(lambda2, 3), 1 / Math.Pow(lambda2, 4)];
            // Keep the original domain rejection even for 0 * nonfinite.
            foreach (var power in powers)
                if (!double.IsFinite(power)) throw new SpatialIndexDomainException("Invalid Schott grid dispersion.");
            SplineField field;
            if (_wavelengthIndependent && _fields.Length != 0)
                field = _fields[0].Field;
            else
            {
                var indices = new double[Nx * Ny * Nz];
                for (var i = 0; i < indices.Length; i++)
                {
                    var square = 0d; for (var c = 0; c < 6; c++) square += Values[11 * i + c + 1] * powers[c];
                    if (!double.IsFinite(square) || square < 0) throw new SpatialIndexDomainException("Invalid Schott grid dispersion.");
                    indices[i] = Values[11 * i] + Math.Sqrt(square);
                    SpatialIndexValidation.Sample(indices[i], Vector3D.Zero);
                }
                field = new SplineField(this, indices);
            }
            var updated = new (double Wave, SplineField Field)[Math.Min(4, _fields.Length + 1)];
            updated[0] = (wavelength, field);
            Array.Copy(_fields, 0, updated, 1, updated.Length - 1);
            Volatile.Write(ref _fields, updated);
            return field;
        }
    }
    public double RefractiveIndex(Vector3D localPosition, double wavelengthNanometers) => Evaluate(localPosition, wavelengthNanometers).Index;
    /// <summary>GGD index-query interpolant, distinct from the continuous volume-gradient interpolant.</summary>
    public double InterfaceRefractiveIndex(Vector3D point, double wavelength)
    {
        SpatialIndexValidation.Input(point, wavelength);
        return SpatialIndexValidation.Sample(Field(wavelength).QueryIndex(point), Vector3D.Zero).Index;
    }
    // GGD queries use four transverse nodes and the full axial spline. The
    // propagation gradient is the derivative of the continuous tensor field.
    // Keep this explicit: Evaluate remains a consistent differentiable field
    // for Gaussian transport and callers requesting an index and its gradient.
    internal SpatialIndexSample PropagationSample(Vector3D point, double wavelength)
    {
        SpatialIndexValidation.Input(point, wavelength);
        if (TryPropagationSample(point, wavelength, out var sample)) return sample;
        throw new SpatialIndexDomainException("The ray has left the finite index grid.");
    }
    // An RK trial can overstep the grid even when its accepted endpoint is
    // inside. Only this ordinary domain rejection is non-throwing.
    internal bool TryPropagationSample(Vector3D point, double wavelength, out SpatialIndexSample sample) =>
        Field(wavelength).TryPropagationSample(point, out sample);
    public SpatialIndexSample Evaluate(Vector3D localPosition, double wavelengthNanometers)
    {
        SpatialIndexValidation.Input(localPosition, wavelengthNanometers);
        var p = Field(wavelengthNanometers).AtGlobal(localPosition);
        return SpatialIndexValidation.Sample(p.Index, p.Gradient);
    }
    internal double AxialTransverseCurvature(double z, double wavelength, bool useX)
    {
        var p = Field(wavelength).AtGlobal(new(0, 0, z)); var gradient = useX ? p.Gradient.X : p.Gradient.Y;
        // Linearize u' = (n_y - u*n_z)/n at the declared axial reference.
        // In canonical p=n_axis*u this is p'=(n_yy-n_y²/n)*y.
        // The affine chief steering is excluded by the Gaussian definition.
        return (useX ? p.Hessian.X : p.Hessian.Y) - gradient * gradient / p.Index;
    }

    internal void ValidateGaussianReferenceAxis()
    {
        // Grid-gradient Gaussian rays are the homogeneous linear component
        // about the declared axis. Native zero pupil rays stay at zero even
        // when the real chief is steered by a linear gradient. No real-ray
        // steering term is removed from physical propagation.
        if (Origin.X > 0 || Origin.Y > 0 || Origin.X + (Nx - 1) * Spacing.X < 0 || Origin.Y + (Ny - 1) * Spacing.Y < 0)
            throw new NotSupportedException("The declared Gaussian axis lies outside the finite grid.");
    }
    internal void ValidateAxialInterval(double start, double end, double wavelength)
    {
        var field = Field(wavelength); var lo = Math.Min(start, end); var hi = Math.Max(start, end);
        _ = field.AtGlobal(new(0, 0, lo)); _ = field.AtGlobal(new(0, 0, hi));
        for (var k = 0; k < Nz - 1; k++)
        {
            var z = Origin.Z + k * Spacing.Z; var h = Spacing.Z;
            if (z + h < lo || z > hi) continue;
            var p = field.AtGlobal(new(0, 0, z)); var q = field.AtGlobal(new(0, 0, z + h));
            var a = 2 * p.Index - 2 * q.Index + h * (p.Gradient.Z + q.Gradient.Z);
            var b = -3 * p.Index + 3 * q.Index - h * (2 * p.Gradient.Z + q.Gradient.Z);
            var c = h * p.Gradient.Z;
            Check(0); Check(1);
            if (a == 0) { if (b != 0) Check(-c / (2 * b)); }
            else
            {
                var d = b * b - 3 * a * c;
                if (d >= 0) { Check((-b + Math.Sqrt(d)) / (3 * a)); Check((-b - Math.Sqrt(d)) / (3 * a)); }
            }
            void Check(double t)
            {
                if (t < 0 || t > 1 || z + t * h < lo || z + t * h > hi) return;
                SpatialIndexValidation.Sample(((a * t + b) * t + c) * t + p.Index, Vector3D.Zero);
            }
        }
    }
    private readonly record struct Differential(double Index, Vector3D Gradient, Vector3D Hessian);
    private sealed class SplineField
    {
        private readonly GridGradientIndexProfile _grid;
        // The eight masks of one Hermite corner are consumed together. Keep
        // one contiguous table per wavelength, with no second packed copy.
        [InlineArray(8)]
        private struct Node { private double _value; }
        private readonly Lazy<Node[]> _globalDerivatives;
        internal SplineField(GridGradientIndexProfile grid, double[] nodes)
        {
            _grid = grid;
            _globalDerivatives = new(() => BuildGlobalDerivatives(nodes), LazyThreadSafetyMode.ExecutionAndPublication);
        }
        private Node[] BuildGlobalDerivatives(double[] nodes)
        {
            var derivatives = new Node[nodes.Length]; var grid = _grid;
            for (var i = 0; i < nodes.Length; i++) derivatives[i][0] = nodes[i];
            for (var mask = 1; mask < 8; mask++)
            {
                var axis = (mask & 1) != 0 ? 0 : (mask & 2) != 0 ? 1 : 2; var source = mask ^ (1 << axis);
                var count = axis == 0 ? grid.Nx : axis == 1 ? grid.Ny : grid.Nz;
                var stride = axis == 0 ? grid.Ny * grid.Nz : axis == 1 ? grid.Nz : 1;
                var h = axis == 0 ? grid.Spacing.X : axis == 1 ? grid.Spacing.Y : grid.Spacing.Z;
                // The two natural endpoints stay zero. Every interior element
                // is overwritten before use on the next line of this axis.
                var values = new double[count];
                var m = new double[count]; var upper = new double[count]; var rhs = new double[count];
                for (var start = 0; start < nodes.Length; start++)
                {
                    if (start / stride % count != 0) continue;
                    for (var i = 0; i < count; i++) values[i] = derivatives[start + i * stride][source];
                    for (var i = 1; i < count - 1; i++)
                    {
                        var d = 4 - upper[i - 1]; upper[i] = 1 / d;
                        rhs[i] = (6 * (values[i - 1] - 2 * values[i] + values[i + 1]) / (h * h) - rhs[i - 1]) / d;
                    }
                    for (var i = count - 2; i >= 1; i--) m[i] = rhs[i] - upper[i] * m[i + 1];
                    for (var i = 0; i < count - 1; i++) derivatives[start + i * stride][mask] = (values[i + 1] - values[i]) / h - h * (2 * m[i] + m[i + 1]) / 6;
                    derivatives[start + (count - 1) * stride][mask] = (values[count - 1] - values[count - 2]) / h + h * (m[count - 2] + 2 * m[count - 1]) / 6;
                }
            }
            return derivatives;
        }
        private readonly record struct GridCell(int X, int Y, int Z, double U, double V, double W);
        private bool TryLocate(Vector3D point, out GridCell cell)
        {
            var g = _grid; var u = (point.X - g.Origin.X) / g.Spacing.X; var v = (point.Y - g.Origin.Y) / g.Spacing.Y;
            var w = (point.Z - g.Origin.Z) / g.Spacing.Z; var ix = Cell(ref u, g.Nx); var iy = Cell(ref v, g.Ny); var iz = Cell(ref w, g.Nz);
            cell = new(ix, iy, iz, u, v, w);
            return ix >= 0 && iy >= 0 && iz >= 0;
        }
        private GridCell Locate(Vector3D point) => TryLocate(point, out var cell) ? cell
            : throw new SpatialIndexDomainException("The ray has left the finite index grid.");
        internal bool TryPropagationSample(Vector3D point, out SpatialIndexSample sample)
        {
            sample = default;
            if (!TryLocate(point, out var cell)) return false;
            var index = QueryIndex(point, cell);
            var gradient = Vector256.IsHardwareAccelerated ? GradientAtCell(cell, _globalDerivatives.Value)
                : AtGlobal(cell, gradientOnly: true).Gradient;
            sample = SpatialIndexValidation.Sample(index, gradient);
            return true;
        }
        internal Differential AtGlobal(Vector3D point) => AtGlobal(Locate(point), gradientOnly: false);
        private Differential AtGlobal(GridCell cell, bool gradientOnly)
        {
            var g = _grid;
            var (ix, iy, iz, u, v, w) = cell;
            Span<double> x = stackalloc double[12]; Span<double> y = stackalloc double[12]; Span<double> z = stackalloc double[12];
            Hermite(u, g.Spacing.X, x, gradientOnly); Hermite(v, g.Spacing.Y, y, gradientOnly); Hermite(w, g.Spacing.Z, z, gradientOnly);
            double n = 0, dx = 0, dy = 0, dz = 0, dxx = 0, dyy = 0, dzz = 0; var derivatives = _globalDerivatives.Value;
            if (gradientOnly)
            {
                // Preserve the exact mask order and multiplication order of the
                // full tensor product. Each corner has eight derivative entries.
                for (var a = 0; a < 2; a++) for (var b = 0; b < 2; b++) for (var c = 0; c < 2; c++)
                {
                    var node = ((ix + a) * g.Ny + iy + b) * g.Nz + iz + c;
                    var p = 2 * a; var q = 2 * b; var r = 2 * c;
                    for (var k = 0; k < 8; k += 2)
                    {
                        var j = q + ((k >> 1) & 1); var l = r + (k >> 2);
                        var even = derivatives[node][k]; var odd = derivatives[node][k + 1];
                        dx += even * x[p + 4] * y[j] * z[l];
                        dy += even * x[p] * y[j + 4] * z[l];
                        dz += even * x[p] * y[j] * z[l + 4];
                        dx += odd * x[p + 5] * y[j] * z[l];
                        dy += odd * x[p + 1] * y[j + 4] * z[l];
                        dz += odd * x[p + 1] * y[j] * z[l + 4];
                    }
                }
                return new(0, new(dx, dy, dz), default);
            }
            for (var a = 0; a < 2; a++) for (var b = 0; b < 2; b++) for (var c = 0; c < 2; c++) for (var mask = 0; mask < 8; mask++)
            {
                var p = 2 * a + (mask & 1); var q = 2 * b + ((mask >> 1) & 1); var r = 2 * c + ((mask >> 2) & 1);
                var f = derivatives[((ix + a) * g.Ny + iy + b) * g.Nz + iz + c][mask];
                dx += f * x[p + 4] * y[q] * z[r]; dy += f * x[p] * y[q + 4] * z[r]; dz += f * x[p] * y[q] * z[r + 4];
                n += f * x[p] * y[q] * z[r];
                dxx += f * x[p + 8] * y[q] * z[r]; dyy += f * x[p] * y[q + 8] * z[r]; dzz += f * x[p] * y[q] * z[r + 8];
            }
            return new(n, new(dx, dy, dz), new(dxx, dyy, dzz));
        }
        private readonly record struct BasisVectors(Vector256<double> A, Vector256<double> B, Vector256<double> C, Vector256<double> D);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static BasisVectors GradientBasis(double t, double h, int axis)
        {
            var cube = t * t * t;
            var twiceCube = 2 * t * t * t;
            var tripleSquare = 3 * t * t;
            var gap = (6 * t * t - 6 * t) / h;
            return new(Vector256.Create(twiceCube - tripleSquare + 1).WithElement(axis, gap),
                Vector256.Create((cube - 2 * t * t + t) * h).WithElement(axis, tripleSquare - 4 * t + 1),
                Vector256.Create(-twiceCube + tripleSquare).WithElement(axis, (-6 * t * t + 6 * t) / h),
                Vector256.Create((cube - t * t) * h).WithElement(axis, tripleSquare - 2 * t));
        }

        private Vector3D GradientAtCell(GridCell cell, Node[] derivatives)
        {
            var g = _grid;
            var x = GradientBasis(cell.U, g.Spacing.X, 0);
            var y = GradientBasis(cell.V, g.Spacing.Y, 1);
            var z = GradientBasis(cell.W, g.Spacing.Z, 2);
            // Accumulate all three derivatives in parallel, but visit corners,
            // masks and factors in the same order as the scalar tensor.
            var sum = Vector256<double>.Zero;
            for (var a = 0; a < 2; a++)
            {
                var x0 = a == 0 ? x.A : x.C; var x1 = a == 0 ? x.B : x.D;
                for (var b = 0; b < 2; b++)
                {
                    var y0 = b == 0 ? y.A : y.C; var y1 = b == 0 ? y.B : y.D;
                    var node = ((cell.X + a) * g.Ny + cell.Y + b) * g.Nz + cell.Z;
                    sum = AddCorner(sum, in derivatives[node], x0, x1, y0, y1, z.A, z.B);
                    sum = AddCorner(sum, in derivatives[node + 1], x0, x1, y0, y1, z.C, z.D);
                }
            }
            return new(sum[0], sum[1], sum[2]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> AddCorner(Vector256<double> sum, in Node entry,
            Vector256<double> x0, Vector256<double> x1, Vector256<double> y0, Vector256<double> y1,
            Vector256<double> z0, Vector256<double> z1)
        {
            sum += Vector256.Create(entry[0]) * x0 * y0 * z0;
            sum += Vector256.Create(entry[1]) * x1 * y0 * z0;
            sum += Vector256.Create(entry[2]) * x0 * y1 * z0;
            sum += Vector256.Create(entry[3]) * x1 * y1 * z0;
            sum += Vector256.Create(entry[4]) * x0 * y0 * z1;
            sum += Vector256.Create(entry[5]) * x1 * y0 * z1;
            sum += Vector256.Create(entry[6]) * x0 * y1 * z1;
            sum += Vector256.Create(entry[7]) * x1 * y1 * z1;
            return sum;
        }
        private static void Hermite(double t, double h, Span<double> b, bool gradientOnly = false)
        {
            b[0] = 2 * t * t * t - 3 * t * t + 1; b[1] = (t * t * t - 2 * t * t + t) * h;
            b[2] = -2 * t * t * t + 3 * t * t; b[3] = (t * t * t - t * t) * h;
            if (b.Length == 4) return;
            b[4] = (6 * t * t - 6 * t) / h; b[5] = 3 * t * t - 4 * t + 1;
            b[6] = (-6 * t * t + 6 * t) / h; b[7] = 3 * t * t - 2 * t;
            if (gradientOnly) return;
            b[8] = (12 * t - 6) / (h * h); b[9] = (6 * t - 4) / h; b[10] = (-12 * t + 6) / (h * h); b[11] = (6 * t - 2) / h;
        }
        internal double QueryIndex(Vector3D point) => QueryIndex(point, Locate(point));
        private double QueryIndex(Vector3D point, GridCell cell)
        {
            var g = _grid;
            var (ix, iy, iz, u, v, w) = cell;
            var sx = QueryWindow(point.X, g.Origin.X, g.Spacing.X, g.Nx);
            var sy = QueryWindow(point.Y, g.Origin.Y, g.Spacing.Y, g.Ny);
            if (Vector256.IsHardwareAccelerated) return QueryVector(cell, sx, sy);
            Span<double> x = stackalloc double[4]; Span<double> y = stackalloc double[4]; Span<double> z = stackalloc double[4];
            Basis(ix - sx, u, x); Basis(iy - sy, v, y); Hermite(w, g.Spacing.Z, z);
            var derivatives = _globalDerivatives.Value; var value = 0d;
            for (var a = 0; a < 4; a++) for (var b = 0; b < 4; b++)
            {
                var index = ((sx + a) * g.Ny + sy + b) * g.Nz + iz;
                var weight = x[a] * y[b];
                value += weight * (derivatives[index][0] * z[0] + derivatives[index][4] * z[1]);
                value += weight * (derivatives[index + 1][0] * z[2] + derivatives[index + 1][4] * z[3]);
            }
            return value;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<double> VectorBasis(int interval, double t)
        {
            var first = Vector256.Create(4d, -9d, 6d, -1d);
            var second = Vector256.Create(-1d, 6d, -9d, 4d);
            var s = 1 - t;
            var linear = interval switch
            {
                0 => Vector256.Create(s, t, 0, 0),
                1 => Vector256.Create(0, s, t, 0),
                2 => Vector256.Create(0, 0, s, t),
                -1 => Vector256.Create(t, 0, 0, 0),
                3 => Vector256.Create(0, 0, 0, s),
                _ => Vector256<double>.Zero
            };
            var left = interval == 1 ? first : interval == 2 ? second : Vector256<double>.Zero;
            var right = interval == 0 ? first : interval == 1 ? second : Vector256<double>.Zero;
            return linear + ((s * s * s - s) * left + (t * t * t - t) * right) / 15d;
        }

        // Vectorize only the independent weights. Axial interpolation and both
        // ordered additions per transverse sample follow the scalar path.
        private double QueryVector(GridCell cell, int sx, int sy)
        {
            var g = _grid; var v = cell.W; var h = g.Spacing.Z;
            var vx = VectorBasis(cell.X - sx, cell.U); var vy = VectorBasis(cell.Y - sy, cell.V);
            var z0 = 2 * v * v * v - 3 * v * v + 1; var z1 = (v * v * v - 2 * v * v + v) * h;
            var z2 = -2 * v * v * v + 3 * v * v; var z3 = (v * v * v - v * v) * h;
            var nodes = _globalDerivatives.Value; var value = 0d;
            var n = (sx * g.Ny + sy) * g.Nz + cell.Z;
            for (var a = 0; a < 4; a++, n += g.Ny * g.Nz)
            {
                var weights = vx[a] * vy;
                value = AddPair(value, nodes, n, weights[0], z0, z1, z2, z3);
                value = AddPair(value, nodes, n + g.Nz, weights[1], z0, z1, z2, z3);
                value = AddPair(value, nodes, n + 2 * g.Nz, weights[2], z0, z1, z2, z3);
                value = AddPair(value, nodes, n + 3 * g.Nz, weights[3], z0, z1, z2, z3);
            }
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double AddPair(double value, Node[] nodes, int i, double weight, double z0, double z1, double z2, double z3)
        {
            value += weight * (nodes[i][0] * z0 + nodes[i][4] * z1);
            value += weight * (nodes[i + 1][0] * z2 + nodes[i + 1][4] * z3);
            return value;
        }

        private static int QueryWindow(double position, double origin, double spacing, int count) =>
            // The signed coordinate bucket and integer origin are separate.
            // Combining them before floor changes even and shifted grids.
            (int)Math.Clamp(Math.Floor(position / spacing) - Math.Truncate(origin / spacing) - (position > 0 ? 0 : 1), 0, count - 4);
        private static int Cell(ref double coordinate, int count)
        {
            const double epsilon = 2.2204460492503131e-16;
            var tolerance = 64 * epsilon * count;
            if (!double.IsFinite(coordinate) || coordinate < -tolerance || coordinate > count - 1 + tolerance)
                return -1;
            coordinate = Math.Clamp(coordinate, 0, count - 1);
            var i = Math.Min(count - 2, (int)Math.Floor(coordinate)); coordinate -= i; return i;
        }
        private static void Basis(int interval, double t, Span<double> b)
        {
            // Solve the two interior natural-spline second derivatives:
            // 4 M1 + M2 = 6 Δ²f1/h², M1 + 4 M2 = 6 Δ²f2/h².
            // These integer coefficients are the exact inverse system, not fitted controls.
            ReadOnlySpan<double> m1 = [4, -9, 6, -1]; ReadOnlySpan<double> m2 = [-1, 6, -9, 4];
            var s = 1 - t;
            for (var i = 0; i < 4; i++)
            {
                var left = interval == 1 ? m1[i] : interval == 2 ? m2[i] : 0;
                var right = interval == 0 ? m1[i] : interval == 1 ? m2[i] : 0;
                b[i] = (i == interval ? s : i == interval + 1 ? t : 0)
                    + ((s * s * s - s) * left + (t * t * t - t) * right) / 15;
            }
        }
    }
}
