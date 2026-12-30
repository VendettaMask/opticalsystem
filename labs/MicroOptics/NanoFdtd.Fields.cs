// Ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Numerics;
using Field = System.Runtime.Intrinsics.Vector128<double>;

namespace OpticalSystemDesign.MicroOptics;

public enum NanoFieldComponent { Ex, Ey, Ez, Hx, Hy, Hz }

public enum NanoFieldPlane { XZ, YZ, XY }

public sealed record NanoFieldMonitor(NanoFieldPlane Plane, double OffsetNm, NanoFieldComponent Component,
    double WavelengthNm, bool IsS = false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoTimeProbe? Probe { get; init; }

    internal void Validate()
    {
        Probe?.Validate();
        if (!Enum.IsDefined(Plane) || !Enum.IsDefined(Component) || !double.IsFinite(OffsetNm)
            || !double.IsFinite(WavelengthNm) || WavelengthNm is < NanoSpectrumSolver.FirstNm or > NanoSpectrumSolver.LastNm)
            throw new InvalidDataException("请检查场监视器的截面、分量、位置和波长。");
    }
}

// Rows increase along the second physical axis. Times of E and H differ
// by dt/2. A live frame is an instantaneous field, never a partial DFT.
public sealed record NanoFieldSlice(NanoFieldMonitor Monitor, int Width, int Height,
    double LeftNm, double BottomNm, double DuNm, double DvNm, int Step, double TimeFs,
    bool IsFrequencyDomain, IReadOnlyList<Complex> Values)
{
    public NanoFieldComponent? DipoleAxis { get; internal init; }
    public NanoTimeTrace? Trace { get; internal init; }
    public NanoDielectricSlice? Dielectric { get; internal init; }
}

internal sealed partial class NanoFdtd
{
    // monitor.cpp fields::get_field, vec.cpp grid_volume::interpolate.
    // Build once for fixed probes. Project positions are in nm relative to
    // the top face of the substrate. The Yee array's third axis points down.
    internal readonly record struct FieldTap(int Index, Complex Weight);

    internal static FieldTap[] ProbeStencil(Grid grid, NanoFieldComponent c, double x, double y, double z,
        NanoDirection incident, double nm, int parity, Func<int, int, int, int> index, bool material = false)
    {
        bool halfX = c is NanoFieldComponent.Ex or NanoFieldComponent.Hy or NanoFieldComponent.Hz;
        bool halfY = c is NanoFieldComponent.Ey or NanoFieldComponent.Hx or NanoFieldComponent.Hz;
        bool halfZ = c is NanoFieldComponent.Ez or NanoFieldComponent.Hx or NanoFieldComponent.Hy;
        double cx = grid.PulseWidthNm > 0 && grid.Nx > 1 ? .5 * grid.Nx : grid.Nx / 2;
        double cy = grid.PulseWidthNm > 0 && grid.Ny > 1 ? .5 * grid.Ny : grid.Ny / 2;
        double px = cx + x / grid.Mesh.Dx - (halfX ? .5 : 0);
        double py = cy + y / grid.Mesh.Dy - (halfY ? .5 : 0);
        double pz = grid.Top - grid.TangentialOffset - z / grid.Mesh.Step - (halfZ ? .5 : 0);
        int ix = (int)Math.Floor(px), iy = (int)Math.Floor(py), iz = (int)Math.Floor(pz);
        double dx = 2 * (px - (ix + .5)), dy = 2 * (py - (iy + .5)), dz = 2 * (pz - (iz + .5));
        Span<double> weights = stackalloc double[8];
        Span<int> corners = stackalloc int[8];
        double sum = 0;
        for (int j = 0; j < 8; j++)
        {
            corners[j] = j;
            weights[j] = .5 * (1 + ((j & 1) == 0 ? -dx : dx))
                * (.5 * (1 + ((j & 2) == 0 ? -dy : dy))) * (.5 * (1 + ((j & 4) == 0 ? -dz : dz)));
            sum += weights[j];
        }
        int count = 8;
        for (int j = 0; j < 8; j++)
        {
            weights[j] += (1 - sum) / 8;
            if (weights[j] < 1e-13) weights[j] = 0;
        }
        for (int j = 0; j < count;)
        {
            if (weights[j] > 0) { j++; continue; }
            weights[j] = weights[--count];
            corners[j] = corners[count];
        }
        bool same = true;
        for (int j = 1; j < count; j++) same &= weights[j] == weights[0];
        var taps = new FieldTap[count];
        // boundaries.cpp locate_point_in_user_volume and S.phase_shift.
        // The sheet source uses array-index phase. Restore the phase origin
        // at the centre of the physical cell for complex field readout.
        double ax = 2 * Math.PI / nm * incident.X * grid.Mesh.Dx;
        double ay = 2 * Math.PI / nm * incident.Y * grid.Mesh.Dy;
        for (int j = 0; j < count; j++)
        {
            int corner = corners[j];
            int a = ix + (corner & 1), b = iy + ((corner >> 1) & 1), k = iz + (corner >> 2);
            if (grid.OpenBoundaries)
            {
                // An open box has distinct high and low faces. Map physical
                // z to the solver's downward axis without any Bloch phase.
                if ((uint)a > grid.Nx || (uint)b > grid.Ny || (uint)k >= grid.Nz)
                    throw new InvalidDataException("采样点超出有限仿真区域。");
                double sign = !material && halfZ ? -1 : 1;
                taps[j] = new(index(a, b, k), sign * (same ? 1d / count : weights[j]));
                continue;
            }
            static int Wrap(int i, int n) => (i % n + n) % n;
            int u = Wrap(a, grid.Nx), v = Wrap(b, grid.Ny);
            double phase = ax * (a - u - cx) + ay * (b - v - cy);
            // E is polar and H axial under reflection of the z coordinate.
            double factor = halfZ ? -1 : 1;
            if (parity != 0 && 2 * u + (halfX ? 1 : 0) > grid.Nx)
            {
                u = grid.Nx - u - (halfX ? 1 : 0);
                factor *= halfX ? -parity : parity;
            }
            double w = same ? 1d / count : weights[j];
            var weight = material ? new Complex(w, 0) : factor * w * Complex.FromPolarCoordinates(1, phase);
            taps[j] = new(index(u, v, Wrap(k, grid.Nz - 1)), weight);
        }
        return taps;
    }

    private readonly record struct FieldGrid(int Width, int Height, double Left, double Bottom, double Du, double Dv)
    {
        internal static FieldGrid Plan(NanoUnitCell cell, Grid grid, NanoFieldMonitor monitor)
        {
            bool yz = monitor.Plane == NanoFieldPlane.YZ;
            bool xy = monitor.Plane == NanoFieldPlane.XY;
            double zmin = -cell.Scene.Thickness - cell.Scene.Margin;
            double zmax = cell.Scene.SourceZ + cell.Scene.Margin;
            double offset = monitor.OffsetNm;
            if (monitor.Probe is { } p && (Math.Abs(p.XNm) > .5 * cell.X || Math.Abs(p.YNm) > .5 * cell.Y
                || p.ZNm < zmin || p.ZNm > zmax))
                throw new InvalidDataException("时域探针超出单元或有效 Z 区间。");
            if (xy ? offset < zmin || offset > zmax : Math.Abs(offset) > .5 * (yz ? cell.X : cell.Y))
                throw new InvalidDataException("场监视器截面超出单元或有效 Z 区间。");
            double du = yz ? grid.Mesh.Dy : grid.Mesh.Dx;
            double dv = xy ? grid.Mesh.Dy : grid.Mesh.Step;
            double width = Math.Ceiling(GridCount(yz ? cell.Y : cell.X, du));
            double height = xy ? Math.Ceiling(GridCount(cell.Y, dv)) :
                1 + Math.Floor(zmax / dv) - Math.Ceiling(zmin / dv);
            if (width * height > 800000 || Math.Max(width, height) > 10000)
                throw new InvalidDataException("场监视器采样过多，请调整网格间距或截面。");
            int nx = (int)width, ny = (int)height;
            return new(nx, ny, -(nx / 2) * du, (xy ? -(ny / 2) : Math.Ceiling(zmin / dv)) * dv, du, dv);
        }
    }

    internal static void CheckMonitor(NanoUnitCell cell, Grid grid)
    {
        if (cell.Scene.FieldMonitor is not { } monitor) return;
        var band = cell.Scene.BlochBand;
        double nm = monitor.WavelengthNm;
        bool sampled = cell.Scene.Precision is { } precision
            ? Enumerable.Range(0, precision.Count).Any(i => Math.Abs(precision.At(i) - nm) <= 1e-9)
            : double.IsInteger(nm) && (band == null || (nm >= band.FirstNm && nm <= band.LastNm));
        if (!sampled) throw new InvalidDataException("场监视器波长须与仿真波段中的采样点一致。");
        FieldGrid.Plan(cell, grid, monitor);
    }

    // dft.cpp::update_dft on the native Yee sites, followed by the same
    // linear interpolation as get_field. Only referenced sites are stored.
    private sealed class FieldRecorder
    {
        private readonly NanoFieldMonitor _monitor;
        private readonly NanoFieldComponent? _dipole;
        private readonly Grid _grid;
        private readonly int _width, _height, _interval;
        private readonly double _du, _dv, _left, _bottom, _scale, _phase, _shift;
        private readonly FieldTap[][] _pixels;
        private readonly int[] _sites;
        private readonly Func<int, Complex> _read;
        private readonly Complex[] _dft;
        private readonly IProgress<NanoFieldSlice>? _live;
        private readonly PointRecorder? _point;
        private readonly NanoDielectricSlice _dielectric;
        private int _step;

        internal FieldRecorder(NanoUnitCell cell, Grid grid, NanoFieldMonitor monitor, double wavelength,
            int parity, Func<int, int, int, int> index, Func<int, Complex> read, IProgress<NanoFieldSlice>? live,
            DielectricMonitor dielectric, CancellationToken token)
            : this(grid, monitor, wavelength, parity, index, read, live, dielectric, token,
                FieldGrid.Plan(cell, grid, monitor), cell.Scene.Incident, null) { }

        internal FieldRecorder(Grid grid, NanoFieldMonitor monitor, double wavelength, int parity,
            Func<int, int, int, int> index, Func<int, Complex> read, IProgress<NanoFieldSlice>? live,
            DielectricMonitor dielectric, CancellationToken token, FieldGrid plane, NanoDirection incident,
            NanoFieldComponent? dipole)
        {
            _dipole = dipole;
            _grid = grid;
            _monitor = monitor;
            _read = read;
            _live = live;
            _scale = grid.Dt / 1000 / Math.Sqrt(2 * Math.PI);
            _phase = 2 * Math.PI / wavelength * grid.Dt;
            _shift = monitor.Component >= NanoFieldComponent.Hx ? .5 : 0;
            if (monitor.Probe is { } p)
            {
                var taps = ProbeStencil(grid, monitor.Component, p.XNm, p.YNm, p.ZNm,
                    incident, wavelength, parity, index);
                _point = new PointRecorder(p, grid, _shift, taps, read);
                _point.Record(0);
            }
            (_width, _height, _left, _bottom, _du, _dv) = plane;
            bool xy = monitor.Plane == NanoFieldPlane.XY, yz = monitor.Plane == NanoFieldPlane.YZ;
            double offset = monitor.OffsetNm;
            _pixels = new FieldTap[_width * _height][];
            var permittivity = new Complex[_pixels.Length];
            _dielectric = new(Array.AsReadOnly(permittivity), dielectric.UsesLorentzPoles);
            var locations = new Dictionary<int, int>();
            for (int j = 0; j < _pixels.Length; j++)
            {
                double u = _left + (j % _width) * _du, v = _bottom + (j / _width) * _dv;
                if ((j & 1023) == 0) token.ThrowIfCancellationRequested();
                double x = yz ? offset : u, y = xy ? v : yz ? u : offset, z = xy ? offset : v;
                permittivity[j] = dielectric.At(grid, x, y, z, parity, index);
                var taps = ProbeStencil(grid, monitor.Component, x, y, z, incident, wavelength, parity, index);
                for (int a = 0; a < taps.Length; a++)
                {
                    int site = taps[a].Index;
                    if (!locations.TryGetValue(site, out int i)) locations[site] = i = locations.Count;
                    taps[a] = taps[a] with { Index = i };
                }
                _pixels[j] = taps;
            }
            _sites = new int[locations.Count];
            foreach (var (site, pos) in locations) _sites[pos] = site;
            _dft = new Complex[_sites.Length];
            _interval = Math.Max(1, grid.Mesh.Steps / Math.Clamp(1000000 / _pixels.Length, 1, 80));
        }

        internal void Record(int step)
        {
            _step = step;
            _point?.Record(step);
            var phase = Complex.FromPolarCoordinates(_scale, _phase * (step - _shift));
            for (int j = 0; j < _sites.Length; j++) _dft[j] += phase * _read(_sites[j]);
            if (_live != null && step % _interval == 0) _live.Report(Slice(false));
        }

        internal NanoFieldSlice Slice(bool dft = true)
        {
            var values = new Complex[_pixels.Length];
            for (int j = 0; j < values.Length; j++)
            {
                foreach (var tap in _pixels[j])
                    values[j] += tap.Weight * (dft ? _dft[tap.Index] : _read(_sites[tap.Index]));
                if (!Complex.IsFinite(values[j]))
                    throw new ArithmeticException("场监视器出现非有限值，请检查网格和材料。");
            }
            return new(_monitor, _width, _height, _left, _bottom, _du, _dv, _step,
                (_step - _shift) * _grid.Dt / 299.792458, dft, Array.AsReadOnly(values))
            {
                DipoleAxis = _dipole,
                Dielectric = _dielectric,
                Trace = dft ? _point?.Finish() : null
            };
        }
    }

    private FieldRecorder RealRecorder(NanoUnitCell cell, Grid grid, NanoFieldMonitor monitor, IProgress<NanoFieldSlice>? live, CancellationToken token)
    {
        double[] field = monitor.Component switch
        {
            NanoFieldComponent.Ex => _ex, NanoFieldComponent.Ey => _ey, NanoFieldComponent.Ez => _ez,
            NanoFieldComponent.Hx => _hx, NanoFieldComponent.Hy => _hy, NanoFieldComponent.Hz => _hz,
            _ => throw new ArgumentOutOfRangeException(nameof(monitor))
        };
        return new(cell, grid, monitor, monitor.WavelengthNm, 0,
            (x, y, k) => k * _plane + y * _nx + x, i => field[i], live, _dielectric!, token);
    }

    private sealed partial class BlochYee
    {
        private Func<int, Complex> Reader(NanoFieldComponent c)
        {
            Field[] field = c switch
            {
                NanoFieldComponent.Ex => _ex, NanoFieldComponent.Ey => _ey, NanoFieldComponent.Ez => _ez,
                NanoFieldComponent.Hx => _hx, NanoFieldComponent.Hy => _hy, NanoFieldComponent.Hz => _hz,
                _ => throw new ArgumentOutOfRangeException(nameof(c))
            };
            return i => Value(field[i]);
        }
    }
}
