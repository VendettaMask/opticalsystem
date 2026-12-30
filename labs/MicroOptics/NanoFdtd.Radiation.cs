// NanoComp/meep v1.25.0, MIT 2005-2022. GPL-2.0-or-later.
// dft.cpp, stress.cpp, near2far.cpp, dft_ldos.cpp. See third_party/meep.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

// Coordinates in nm. Positive Cartesian normal, aperture in homogeneous air.
public sealed record NanoRadiationMonitor(NanoFieldPlane Plane, double X, double Y, double Z,
    double Width, double Height, double Wavelength, double TargetX, double TargetY, double TargetZ,
    bool Ldos = true)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Decompose { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CenteredFlux { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoEnergyVolume? EnergyVolume { get; init; }
    internal int Normal => Plane switch { NanoFieldPlane.YZ => 0, NanoFieldPlane.XZ => 1, _ => 2 };
    internal double[] Extent => Plane switch
    {
        NanoFieldPlane.YZ => [0, Width, Height],
        NanoFieldPlane.XZ => [Width, 0, Height],
        _ => [Width, Height, 0]
    };

    internal void Validate(NanoScene scene, NanoFinitePlan plan)
    {
        double[] p = [X, Y, Z], target = [TargetX, TargetY, TargetZ], limits = [plan.HalfX, plan.HalfY, plan.HalfZ];
        EnergyVolume?.Validate(plan);
        if (Decompose && Plane != NanoFieldPlane.XY)
            throw new InvalidDataException("真空零级模式分解仅支持 XY 积分面。");
        var d = Extent;
        double h = plan.Mesh.Step;
        if (Plane is not (NanoFieldPlane.XY or NanoFieldPlane.YZ or NanoFieldPlane.XZ) || !NanoScene.Positive(Width, Height) ||
            !(Wavelength >= NanoSpectrumSolver.FirstNm && Wavelength <= NanoSpectrumSolver.LastNm) ||
            !double.IsFinite(X + Y + Z) || target.Any(v => !(Math.Abs(v) <= 1e9)) ||
            Enumerable.Range(0, 3).Any(i => Math.Abs(p[i]) + d[i] / 2 + h > limits[i]) ||
            Math.Abs(target[Normal] - p[Normal]) <= h)
            throw new InvalidDataException("请检查积分面尺寸、波长和远场目标位置。");
        // In an uncentered flux pair the tangential grids coincide. On
        // a magnetic plane E would have two layers but H only one.
        double magneticPlane = p[Normal] / h - .5;
        if (!CenteredFlux && magneticPlane == Math.Floor(magneticPlane))
            throw new InvalidDataException("积分面落在磁场网格点，请调整法向坐标。");
        if (24 * (Math.Ceiling(Width / h) + 2) * (Math.Ceiling(Height / h) + 2) > 800000)
            throw new InvalidDataException("场监视器采样过多，请调整网格间距或截面。");
        if (new NanoYeeGeometry(scene, h).Point(X / h, Y / h, Z / h) != null)
            throw new InvalidDataException("近远场积分面须位于真空中。");
        if (Ldos && scene.Finite!.Sources(scene).Select(s => s.Pulse).Distinct().Skip(1).Any())
            throw new InvalidDataException("计算 LDOS 需要所有光源使用相同的时间波形。");
    }
}

public sealed record NanoRadiationResult(NanoRadiationMonitor Monitor, double Flux,
    double ForceX, double ForceY, double ForceZ, Complex[] FarField, double? Ldos, Complex F, Complex J)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoModeCoefficient[]? Modes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoEnergy? Energy { get; init; }
}

internal sealed partial class NanoFdtd
{
    private sealed partial class FiniteYee
    {
        // Physical z increases opposite to the internal plane counter.
        // Reuse the actual Yee taps for both native and centered grids.
        private sealed partial class SurfaceRecorder
        {
            private sealed record Site(double[] Position, double Weight, FieldTap[] Taps)
            {
                internal Complex Value;
                internal Complex Stress;
            }

            private readonly FiniteYee _solver;
            private readonly NanoRadiationMonitor _settings;
            private readonly double _dt, _h, _omega;
            private readonly int _forcePeriod;
            private readonly EnergyRecorder? _energy;
            private readonly Site[][] _yee = new Site[6][];
            private readonly Site[][] _centered = new Site[6][];
            private Complex _f, _j;
            private double _jsum;

            internal SurfaceRecorder(FiniteYee solver, NanoScene scene, NanoRadiationMonitor settings, NanoFinitePlan plan,
                CancellationToken token)
            {
                _solver = solver;
                _settings = settings;
                double step = plan.Mesh.Step;
                _dt = solver._grid.Dt / 1000;
                if (settings.EnergyVolume != null) _energy = new(solver, settings.EnergyVolume, plan);
                _h = step / 1000;
                _omega = 2 * Math.PI * (1000 / settings.Wavelength);
                // sources.cpp::gaussian_bandwidth and fields::add_dft. In
                // Scheme v1.25 the force overload uses auto decimation, the
                // scalar flux and near2far (nperiods=1) calls pass one.
                double sourceMax = scene.Finite!.Sources(scene).Where(s => s.Profile?.EndFs == null && s.Profile?.Current == null)
                    .Select(s => 1000 / s.WavelengthNm + .5 * Math.Sqrt(-2 * Math.Log(1e-7)) /
                        (s.WidthNm / 1000 * Math.PI)).DefaultIfEmpty(0).Max();
                _forcePeriod = sourceMax > 0 ? Math.Max(1, (int)Math.Floor(1 /
                    (_dt * (1000 / settings.Wavelength + sourceMax)))) : 1;
                var geometry = new NanoYeeGeometry(scene, step);
                var size = settings.Extent;
                double[] pos = [settings.X, settings.Y, settings.Z];
                for (int c = 0; c < 6; c++)
                {
                    _yee[c] = Build(c, false);
                    _centered[c] = Build(c, true);
                }

                Site[] Build(int c, bool centered)
                {
                    // loop_in_chunks.cpp::compute_boundary_weights, with unit
                    // weight on the normal. Dielectric sites are cell centers.
                    double[] Axis(int d, out double first)
                    {
                        double offset = centered || ((c % 3 == d) != (c >= 3)) ? .5 : 0;
                        var (start, weights) = NanoSourceProfile.Boundary(pos[d] / step - offset, size[d] / step);
                        first = start + offset;
                        return weights;
                    }
                    var wx = Axis(0, out var x0);
                    var wy = Axis(1, out var y0);
                    var wz = Axis(2, out var z0);
                    var sites = new List<Site>();
                    for (int x = 0; x < wx.Length; x++)
                    for (int y = 0; y < wy.Length; y++)
                    for (int z = 0; z < wz.Length; z++)
                    {
                        if ((sites.Count & 511) == 0) token.ThrowIfCancellationRequested();
                        double xg = x + x0, yg = y + y0, zg = z + z0;
                        if (geometry.Point(xg, yg, zg) != null)
                            throw new InvalidDataException("近远场积分面须位于真空中。");
                        var taps = ProbeStencil(solver._grid, (NanoFieldComponent)c, xg * step, yg * step, zg * step,
                            default, 1, 0, solver.Index);
                        sites.Add(new([xg * _h, yg * _h, zg * _h], _h * _h * wx[x] * wy[y] * wz[z], taps));
                    }
                    return sites.ToArray();
                }
            }

            internal void Record(int step)
            {
                double scale = _dt / Math.Sqrt(2 * Math.PI);
                double t = step * _dt;
                var e = Complex.FromPolarCoordinates(scale, _omega * t);
                var h = Complex.FromPolarCoordinates(scale, _omega * (t - _dt * .5));
                for (int c = 0; c < 6; c++)
                {
                    var field = _solver._field[c];
                    var phase = c < 3 ? e : h;
                    bool force = step % _forcePeriod == 0;
                    Accumulate(_yee[c], field, phase, force ? _forcePeriod : 0);
                    if (force || _settings.CenteredFlux)
                        Accumulate(_centered[c], field, phase, force ? _forcePeriod : 0);
                }
                _energy?.Record(e,h);
                if (!_settings.Ldos) return;
                // dft_ldos::update. Meep assumes a common src_time on all currents.
                double sum = 0;
                Complex Overlap(Injection[] sources)
                {
                    Complex v = 0;
                    foreach (var source in sources)
                    {
                        var field = _solver._field[source.Axis];
                        double weight = Math.Pow(1 / _h, source.EmptyAxes);
                        foreach (var tap in source.Taps)
                        {
                            var a = weight * tap.Weight;
                            v += field[tap.Index] * Complex.Conjugate(a);
                            sum += a.Magnitude;
                        }
                    }
                    return v;
                }
                _f += e * Overlap(_solver._electric) + h * Overlap(_solver._magnetic);
                _jsum = sum * Math.Sqrt(_h * _h * _h);
                var pulse = (_solver._electric.Length == 0 ? _solver._magnetic : _solver._electric)[0].Pulse;
                _j += e * pulse.Current(t, _dt).Real;
            }

            private static void Accumulate(Site[] sites, double[] field, Complex phase, int period)
            {
                foreach (var site in sites)
                {
                    double value = 0;
                    foreach (var tap in site.Taps) value += tap.Weight.Real * field[tap.Index];
                    site.Value += value * phase;
                    if (period > 0) site.Stress += (value * period) * phase;
                }
            }

            internal NanoRadiationResult Finish(CancellationToken token)
            {
                int n = _settings.Normal;
                var far = new Complex[6];
                double[] target = [_settings.TargetX / 1000, _settings.TargetY / 1000, _settings.TargetZ / 1000];
                var force = new double[3];
                double flux = 0;
                // dft.cpp::add_dft_flux and dft_flux::flux. The Python
                // overload defaults to centred fields. The legacy Scheme
                // overload in this workspace uses the original Yee sites.
                var fluxSites = _settings.CenteredFlux ? _centered : _yee;
                for (int j = 0; j < 2; j++)
                {
                    int a = (n + 1 + j) % 3, b = (n + 2 - j) % 3;
                    int sign = j == 0 ? 1 : -1;
                    var e = fluxSites[a];
                    var h = fluxSites[b + 3];
                    if (e.Length > h.Length) throw new InvalidDataException("积分面落在磁场网格点，请调整法向坐标。");
                    for (int k = 0; k < e.Length; k++)
                        flux += sign * e[k].Weight * (e[k].Value * Complex.Conjugate(h[k].Value)).Real;
                    // fields::add_dft_near2far, dft_near2far::farfield_lowlevel
                    for (int m = 0; m < 2; m++)
                    foreach (var sample in _yee[a + 3 * m])
                    {
                        token.ThrowIfCancellationRequested();
                        Green3D(far, target, _omega, sample.Position, b + 3 * (1 - m),
                            (m == 0 ? -sign : sign) * sample.Weight * sample.Value);
                    }
                }
                // stress.cpp::add_dft_force and stress_sum: diagonal on the
                // native Yee sites, off-diagonal on the shared centered grid.
                for (int c = 0; c < 6; c++)
                {
                    int d = c % 3;
                    foreach (var v in _yee[c])
                        force[n] += (d == n ? .5 : -.5) * v.Weight * Abs2(v.Stress);
                    if (d == n) continue;
                    var other = _centered[c - d + n];
                    for (int i = 0; i < other.Length; i++)
                    {
                        var v = _centered[c][i];
                        force[d] += v.Weight * (v.Stress * Complex.Conjugate(other[i].Stress)).Real;
                    }
                }
                double? density = null;
                if (_settings.Ldos)
                {
                    density = (4 / Math.PI * -.5 / (_jsum * _jsum)) *
                        (_f * Complex.Conjugate(_j)).Real / Abs2(_j);
                    if (!double.IsFinite(density.Value)) throw new ArithmeticException("LDOS 源电流为零或未收敛。");
                }
                if (!double.IsFinite(flux + force.Sum()) || far.Any(x => !double.IsFinite(x.Real + x.Imaginary)))
                    throw new ArithmeticException("积分面复场未收敛。");
                return new(_settings, flux, force[0], force[1], force[2], far, density, _f, _j)
                {
                    Energy = _energy?.Finish(),
                    Modes = _settings.Decompose ? [Project(false), Project(true)] : null
                };
            }

            private static double Abs2(Complex x) => x.Real * x.Real + x.Imaginary * x.Imaginary;

            // near2far.cpp::green3d. Cartesian vacuum specialization (epsilon=mu=1).
            private static void Green3D(Complex[] eh, double[] x, double k, double[] x0, int component, Complex f0)
            {
                Span<double> r = stackalloc double[3] { x[0] - x0[0], x[1] - x0[1], x[2] - x0[2] };
                double distance = Math.Sqrt(r[0] * r[0] + r[1] * r[1] + r[2] * r[2]);
                for (int j = 0; j < 3; j++) r[j] /= distance;
                double kr = k * distance, ikr2 = -kr * kr;
                var ikr = new Complex(0, kr);
                var factor = f0 * Complex.FromPolarCoordinates(k / (4 * Math.PI * distance), kr + Math.PI * .5);
                int axis = component % 3, group = component - axis;
                var t1 = 1 - 1 / ikr + 1 / ikr2;
                var t2 = (-1 + 3 / ikr - 3 / ikr2) * r[axis];
                var t3 = 1 - 1 / ikr;
                for (int j = 0; j < 3; j++)
                {
                    double cross = axis == j ? 0 : axis == (j + 2) % 3 ? r[(j + 1) % 3] : -r[(j + 2) % 3];
                    eh[group + j] += factor * ((axis == j ? t1 : 0) + t2 * r[j]);
                    eh[3 - group + j] += (group == 0 ? factor : -factor) * t3 * cross;
                }
            }
        }
    }
}
