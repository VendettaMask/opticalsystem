// Cartesian finite domain. Ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Numerics;
using System.Runtime.CompilerServices;

namespace OpticalSystemDesign.MicroOptics;

public sealed record NanoElectricDipole(NanoFieldComponent Axis, double XNm, double YNm, double ZNm);

public sealed record NanoFiniteDomain(double SizeXNm, double SizeYNm, double SizeZNm,
    bool IncludeSubstrate, NanoElectricDipole Dipole)
{
    // Project dimensions include the absorbing layers. Centre the origin
    // on a Yee vertex even if a requested side is not an even multiple.
    internal (double X, double Y, double Z) Counts(double step)
    {
        double Count(double length) => 2 * Math.Ceiling(NanoFdtd.GridCount(length, 2 * step));
        return (Count(SizeXNm), Count(SizeYNm), Count(SizeZNm));
    }

    public (double X, double Y, double Z, double Pml) HalfExtents(double step, NanoPmlOptions? pml)
    {
        var (x, y, z) = Counts(step);
        double Half(double n, double length) => double.IsFinite(n) && n >= 2 ? n * step / 2 : length / 2;
        return (Half(x, SizeXNm), Half(y, SizeYNm), Half(z, SizeZNm), pml?.ThicknessNm ?? NanoFdtd.Pml * step);
    }

    internal void Validate(NanoScene scene)
    {
        if (!NanoScene.Positive(SizeXNm, SizeYNm, SizeZNm) || Dipole == null ||
            Dipole.Axis is not (NanoFieldComponent.Ex or NanoFieldComponent.Ey or NanoFieldComponent.Ez) ||
            !double.IsFinite(Dipole.XNm) || !double.IsFinite(Dipole.YNm) || !double.IsFinite(Dipole.ZNm))
            throw new InvalidDataException("请检查有限区域尺寸和电偶极子的方向、坐标。");
        if (scene.FieldMonitor == null) throw new InvalidDataException("有限器件须启用场监视器。");
        if (scene.Solver != NanoSolver.Fdtd || scene.BlochBand != null || scene.Precision != null ||
            scene.SubpixelInterfaces || scene.CheckMesh || scene.AutoMesh || scene.IncidenceDegrees != 0 ||
            scene.AzimuthDegrees != 0 || scene.FieldMonitor?.IsS == true)
            throw new InvalidDataException("有限器件使用手动网格和电偶极子，请关闭周期求解及双网格选项。");
        if (scene.Wavelength is < NanoSpectrumSolver.FirstNm or > NanoSpectrumSolver.LastNm)
            throw new InvalidDataException("电偶极子中心波长须在 450–750 nm 内。");
    }
}

public sealed record NanoFinitePlan(NanoMeshPlan Mesh, int Nx, int Ny, int Nz, double DtFs, int ObjectCount)
{
    public long Cells => (long)Nx * Ny * Nz;
    public double Courant => DtFs * 299.792458 / Mesh.Step;
    public double HalfX => Nx * Mesh.Step / 2 - Mesh.PmlThicknessNm;
    public double HalfY => Ny * Mesh.Step / 2 - Mesh.PmlThicknessNm;
    public double HalfZ => Nz * Mesh.Step / 2 - Mesh.PmlThicknessNm;
}

// A dipole run produces a total field. It has no incident plane-wave
// normalization, diffraction orders, transmission or reflection spectrum.
public static class NanoFiniteSolver
{
    public static NanoFinitePlan Plan(NanoScene scene) => NanoFdtd.PlanFinite(scene);

    public static NanoFieldSlice Calculate(NanoScene scene, IProgress<NanoProgress>? progress = null,
        CancellationToken cancellation = default, IProgress<NanoFieldSlice>? live = null) =>
        NanoFdtd.RunFinite(scene, progress, cancellation, live);
}

internal sealed partial class NanoFdtd
{
    internal static NanoFinitePlan PlanFinite(NanoScene scene)
    {
        var d = scene.Validate().Finite ?? throw new InvalidDataException("请先选择有限器件。");
        var m = scene.FieldMonitor!;
        double h = scene.MeshStep;
        double depth = scene.Pml?.ThicknessNm ?? Pml * h;
        if (depth < h) throw new InvalidDataException("有限器件的 PML 至少需要一个网格。");
        var (x, y, z) = d.Counts(h);
        if (x < 4 || y < 4 || z < 4 || !double.IsFinite(x * y * z) || x * y * z > 800000 ||
            Math.Max(x, Math.Max(y, z)) > 10000)
            throw new InvalidDataException(FormattableString.Invariant($"FDTD · {x:G7} × {y:G7} × {z:G7} · {x * y * z:G7}\n") +
                "有限区域每轴须为 4 到 10000 格，总数上限为 800000 格。");
        double dt = Math.Min(.4 * h, 8);
        double width = scene.GaussianWidthFs * 299.792458 ?? 500;
        if (width < dt) throw new InvalidDataException("高斯脉冲宽度小于一个时间步，请增大宽度或细化网格。");
        if (h > NanoSpectrumSolver.FirstNm / 10d)
            throw new InvalidDataException("FDTD 网格过粗，无法解析结构或最短波长，请减小网格间距。");
        if (!double.IsFinite(width) || width / dt > 240000)
            throw new InvalidDataException("FDTD 时间步数超出上限，请检查网格和结构尺寸。");
        var source = new NanoMeepGaussian(2 * Math.PI / scene.Wavelength, width);
        double endTime = source.LastTime + scene.TimeWindowFs * (299.792458 / 1000);
        if (endTime / (dt / 1000) > 240000)
            throw new InvalidDataException("FDTD 时间步数超出上限，请检查网格和结构尺寸。");
        int steps = NanoMeepGaussian.StepsUntil(dt, endTime);
        if (x * y * z * steps > 12e9)
            throw new InvalidDataException("有限区域总更新次数超过 120 亿，请缩小区域或缩短仿真时长。");
        var mesh = new NanoMeshPlan(h, h, h, h, steps)
        {
            PmlThicknessNm = depth, GaussianWidthFs = width / 299.792458
        };
        var plan = new NanoFinitePlan(mesh, (int)x, (int)y, (int)z, dt / 299.792458,
            scene.Structures.Sum(o => o.CountX * o.CountY));
        bool Inside(double a, double b, double c, double margin = 0) =>
            Math.Abs(a) + margin <= plan.HalfX && Math.Abs(b) + margin <= plan.HalfY && Math.Abs(c) + margin <= plan.HalfZ;
        if (!Inside(d.Dipole.XNm, d.Dipole.YNm, d.Dipole.ZNm, h))
            throw new InvalidDataException("电偶极子须在吸收层内侧，距离 PML 至少一个网格。");
        if (d.IncludeSubstrate && !Inside(scene.BaseX / 2, scene.BaseY / 2, scene.Thickness) ||
            scene.Structures.Any(o => !Inside(Math.Abs(o.X) + ((o.CountX - 1) * o.PitchX + o.SizeX) / 2,
                Math.Abs(o.Y) + ((o.CountY - 1) * o.PitchY + o.SizeY) / 2, Math.Abs(o.Z) + o.Height / 2)))
            throw new InvalidDataException("有限基底或阵列进入 PML，请增大区域或缩小结构。");
        double half = m.Plane switch { NanoFieldPlane.XY => plan.HalfZ, NanoFieldPlane.XZ => plan.HalfY, _ => plan.HalfX };
        if (Math.Abs(m.OffsetNm) > half || m.Probe is { } p && !Inside(p.XNm, p.YNm, p.ZNm))
            throw new InvalidDataException("截面或时域探针须在有限区域的 PML 内侧。");
        return plan;
    }

    private static FieldGrid FinitePlane(NanoFinitePlan plan, NanoFieldMonitor monitor)
    {
        double h = plan.Mesh.Step;
        int u = (int)Math.Floor((monitor.Plane == NanoFieldPlane.YZ ? plan.HalfY : plan.HalfX) / h);
        int v = (int)Math.Floor((monitor.Plane == NanoFieldPlane.XY ? plan.HalfY : plan.HalfZ) / h);
        return new(2 * u + 1, 2 * v + 1, -u * h, -v * h, h, h);
    }

    internal static NanoFieldSlice RunFinite(NanoScene scene, IProgress<NanoProgress>? progress, CancellationToken token,
        IProgress<NanoFieldSlice>? live, Action<int, Func<NanoFieldComponent, double, double, double, double>>? inspect = null)
    {
        token.ThrowIfCancellationRequested();
        var plan = PlanFinite(scene);
        var solver = new FiniteYee(scene, plan, token);
        return solver.Run(scene, plan, progress, token, live, inspect);
    }

    private sealed class FiniteYee
    {
        private readonly Grid _grid;
        private readonly int _row, _plane;
        private readonly double[][] _field, _flux, _u, _w;
        private readonly NanoMeepPml[][] _pml;
        private readonly DielectricMonitor _dielectric;
        private readonly Oscillator[] _poles;
        private readonly NanoMeepGaussian _source;
        private readonly FieldTap[] _injection;
        private readonly int _axis;

        private int Index(int x, int y, int k) => k * _plane + y * _row + x;

        internal FiniteYee(NanoScene scene, NanoFinitePlan plan, CancellationToken token)
        {
            var point = scene.Finite!.Dipole;
            var m = scene.FieldMonitor!;
            double h = plan.Mesh.Step, dt = Math.Min(.4 * h, 8);
            int depth = (int)Math.Ceiling(plan.Mesh.PmlThicknessNm / h);
            _grid = new(plan.Mesh, plan.Nx, plan.Ny, plan.Nz + 1, 0, 0, 0, depth, plan.Nz / 2, plan.Nz, dt, [])
                { OpenBoundaries = true };
            _row = plan.Nx + 1;
            _plane = _row * (plan.Ny + 1);
            int length = _plane * (plan.Nz + 1);
            double[][] Group() => Enumerable.Range(0, 6).Select(_ => new double[length]).ToArray();
            _field = Group();
            _flux = Group();
            _u = Group();
            _w = Group();
            _dielectric = new(length, m.WavelengthNm);
            _pml = new NanoMeepPml[6][];
            int[] counts = [plan.Nx, plan.Ny, plan.Nz];
            for (int a = 0; a < 6; a++)
                _pml[a] = NanoMeepPml.Layers(counts[a % 3] + 1, depth, h, dt, a >= 3, scene.Pml);
            _source = new(2 * Math.PI / scene.Wavelength, scene.GaussianWidthFs * 299.792458 ?? 500);
            _axis = (int)point.Axis;
            _injection = PointSource(point, h);
            var geometry = new NanoYeeGeometry(scene, h);
            var poles = new List<Oscillator>();
            for (int a = 0; a < 3; a++)
            {
                var sites = new List<int>[] { [], [], [], [] };
                for (int k = 0; k < plan.Nz; k++)
                for (int y = 0; y < plan.Ny; y++)
                for (int x = 0; x < plan.Nx; x++)
                {
                    int i = Index(x, y, k);
                    if ((x & 1023) == 0) token.ThrowIfCancellationRequested();
                    if (geometry.Point(x - plan.Nx / 2 + (a == 0 ? .5 : 0),
                        y - plan.Ny / 2 + (a == 1 ? .5 : 0), plan.Nz / 2 - k - (a == 2 ? .5 : 0)) is not { } mat) continue;
                    sites[(int)mat].Add(i);
                    _dielectric.Assign(a, i, 1, mat);
                }
                for (int j = 0; j < sites.Length; j++)
                {
                    if (sites[j].Count == 0) continue;
                    var indices = sites[j].ToArray();
                    foreach (var pole in Fits[j]) poles.Add(new(pole, dt, _field[a], indices));
                }
            }
            _poles = poles.ToArray();
        }

        // loop_in_chunks.cpp::compute_boundary_weights, empty dimensions
        // without snapping. The z basis of E is reversed in array coordinates.
        private FieldTap[] PointSource(NanoElectricDipole source, double h)
        {
            var taps = new List<FieldTap>(8);
            double[] r = [source.XNm / h, source.YNm / h, -source.ZNm / h];
            r[_axis] -= .5;
            int[] start = [(int)Math.Floor(r[0]), (int)Math.Floor(r[1]), (int)Math.Floor(r[2])];
            for (int k = 0; k < 8; k++)
            {
                int x = start[0] + (k & 1), y = start[1] + ((k >> 1) & 1), z = start[2] + (k >> 2);
                double weight = (1 - Math.Abs(x - r[0])) * (1 - Math.Abs(y - r[1])) * (1 - Math.Abs(z - r[2]));
                if (weight > 0) taps.Add(new(Index(x + _grid.Nx / 2, y + _grid.Ny / 2, z + _grid.Top),
                    _axis == 2 ? -weight : weight));
            }
            return taps.ToArray();
        }

        private double Read(NanoFieldComponent component, double x, double y, double z)
        {
            double value = 0;
            foreach (var tap in ProbeStencil(_grid, component, x, y, z, default, 1, 0, Index))
                value += tap.Weight.Real * _field[(int)component][tap.Index];
            return value;
        }

        internal NanoFieldSlice Run(NanoScene scene, NanoFinitePlan plan, IProgress<NanoProgress>? progress,
            CancellationToken token, IProgress<NanoFieldSlice>? live,
            Action<int, Func<NanoFieldComponent, double, double, double, double>>? inspect)
        {
            var m = scene.FieldMonitor!;
            var recorder = new FieldRecorder(_grid, m, m.WavelengthNm, 0, Index, i => _field[(int)m.Component][i],
                live, _dielectric, token, FinitePlane(plan, m), default, scene.Finite!.Dipole.Axis);
            int steps = plan.Mesh.Steps;
            int interval = Math.Max(1, steps / 400);
            for (int step = 0; step < steps; step++)
            {
                token.ThrowIfCancellationRequested();
                if (step % interval == 0) progress?.Report(new(step, steps) { ElapsedFs = step * plan.DtFs });
                Advance(3);
                foreach (var pole in _poles) pole.Prepare();
                Advance(0);
                var current = _source.PointIncrement(step, _grid.Dt, plan.Mesh.Step);
                if (current != 0)
                    foreach (var tap in _injection)
                        _flux[_axis][tap.Index] += tap.Weight.Real * current;
                UpdateFields(0);
                foreach (var pole in _poles) pole.Subtract();
                recorder.Record(step + 1);
                inspect?.Invoke(step + 1, Read);
            }
            token.ThrowIfCancellationRequested();
            var result = recorder.Slice();
            progress?.Report(new(steps, steps) { ElapsedFs = steps * plan.DtFs });
            return result;
        }

        // step_db.cpp::step_db and step_generic.cpp::step_curl. For each
        // component use both transverse directions, including at corners.
        // No k-point: omit all vertices on either metal face, not half-edges.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Advance(int group)
        {
            bool magnetic = group == 3;
            double scale = (magnetic ? -1 : 1) * _grid.Dt / _grid.Mesh.Step;
            Span<int> strides = stackalloc int[3] { 1, _row, _plane };
            for (int axis = 0; axis < 3; axis++)
            {
                int a = (axis + 1) % 3, b = (axis + 2) % 3;
                var g1 = _field[3 - group + b];
                var g2 = _field[3 - group + a];
                var f = _flux[group + axis];
                var u = _u[group + axis];
                int da = magnetic ? strides[a] : -strides[a];
                int db = magnetic ? strides[b] : -strides[b];
                int x0 = (axis == 0) == magnetic ? 1 : 0;
                int y0 = (axis == 1) == magnetic ? 1 : 0;
                int k0 = (axis == 2) == magnetic ? 1 : 0;
                for (int k = k0; k < _grid.Nz - 1; k++)
                for (int y = y0; y < _grid.Ny; y++)
                {
                    var py = _pml[group + 1][y];
                    var pz = _pml[group + 2][k];
                    for (int x = x0, i = Index(x0, y, k); x < _grid.Nx; x++, i++)
                    {
                        var px = _pml[group][x];
                        var p = a == 0 ? px : a == 1 ? py : pz;
                        var q = b == 0 ? px : b == 1 ? py : pz;
                        double curl = magnetic
                            ? g1[i + da] - g1[i] + g2[i] - g2[i + db]
                            : g1[i] - g1[i + da] + g2[i + db] - g2[i];
                        double old = u[i];
                        u[i] = ((p.Kappa - p.Sigma) * old + scale * curl) * (1 / (p.Kappa + p.Sigma));
                        f[i] = (1 / (q.Kappa + q.Sigma)) * ((q.Kappa - q.Sigma) * f[i] + u[i] - old);
                    }
                }
            }
            if (magnetic) UpdateFields(group);
        }

        // step_generic.cpp::step_update_EDHB with isotropic high-frequency
        // epsilon and mu of one. The longitudinal W sees the other half-grid.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void UpdateFields(int group)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                int component = group + axis;
                var f = _field[component];
                var w = _w[component];
                var flux = _flux[component];
                var layers = _pml[component];
                for (int k = 0; k < _grid.Nz - 1; k++)
                for (int y = 0; y < _grid.Ny; y++)
                for (int x = 0, i = Index(0, y, k); x < _grid.Nx; x++, i++)
                {
                    var p = layers[axis == 0 ? x : axis == 1 ? y : k];
                    double previous = w[i];
                    w[i] = flux[i];
                    if (p.KappaW == 1 && p.SigmaW == 0) f[i] = w[i];
                    else f[i] += (p.KappaW + p.SigmaW) * w[i] - (p.KappaW - p.SigmaW) * previous;
                }
            }
        }
    }
}
