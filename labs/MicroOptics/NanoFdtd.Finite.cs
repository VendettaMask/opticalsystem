// Cartesian finite domain. Ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Numerics;
using System.Runtime.CompilerServices;

namespace OpticalSystemDesign.MicroOptics;

public record NanoDipole(NanoFieldComponent Axis, double XNm, double YNm, double ZNm)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsMagnetic => Axis is NanoFieldComponent.Hx or NanoFieldComponent.Hy or NanoFieldComponent.Hz;
}

// Preserve the original point-source constructor for callers of the v11 model.
public sealed record NanoElectricDipole(NanoFieldComponent Axis, double XNm, double YNm, double ZNm)
    : NanoDipole(Axis, XNm, YNm, ZNm);

public sealed record NanoNonlinearity(NanoMaterial Material, double EChi2, double EChi3, double HChi2, double HChi3);

// A member of Meep's sources list. The original scene properties still
// describe entry zero so older project files keep their original meaning.
public sealed record NanoExcitation(NanoDipole Dipole, NanoSourceProfile? Profile, double WavelengthNm,
    double? GaussianWidthFs)
{
    internal double WidthNm => GaussianWidthFs * 299.792458 ?? 500;
    internal NanoMeepGaussian Pulse => new(2 * Math.PI / WavelengthNm, WidthNm, Profile);
}

public sealed record NanoFiniteDomain(double SizeXNm, double SizeYNm, double SizeZNm,
    bool IncludeSubstrate, NanoDipole Dipole)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoSourceProfile? Source { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool VerifyMesh { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoExcitation[]? AdditionalSources { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoRadiationMonitor? Radiation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoNonlinearity? Nonlinearity { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoMeepMedium[]? Media { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public uint? RandomSeed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoFiniteBoundaries? Boundaries { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoContinuousWave? SolveCw { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Threads { get; init; }

    public IEnumerable<NanoExcitation> Sources(NanoScene scene) =>
        (AdditionalSources ?? []).Prepend(new(Dipole, Source, scene.Wavelength, scene.GaussianWidthFs));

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
        if (Nonlinearity is { } chi && (!Enum.IsDefined(chi.Material) ||
            !double.IsFinite(chi.EChi2 + chi.EChi3 + chi.HChi2 + chi.HChi3)))
            throw new InvalidDataException("请检查非线性材料系数。");
        if (Media != null)
        {
            if (Media.Length is < 1 or > 4 || Media.Any(m => m == null) ||
                Media.Select(m => m.Material).Distinct().Count() != Media.Length)
                throw new InvalidDataException("每种材料只能指定一次介质参数。");
            foreach (var m in Media)
            {
                m.Validate();
                if (m.Grid != null && scene.Structures.Any(o => o.Material == m.Material && o.Shape != NanoShape.Box))
                    throw new InvalidDataException("连续材料网格需要长方体或有限基底。");
            }
            if (SolveCw != null) throw new InvalidDataException("自定义介质仅用于时域计算。");
            if (scene.SubpixelInterfaces && (Media.Any(m => m.Grid != null) ||
                scene.Structures.Any(o => o.Shape is not (NanoShape.Box or NanoShape.Cylinder) || o.Operation != NanoOperation.Union)))
                throw new InvalidDataException("自定义介质的亚像素平均支持长方体、圆柱与有限基底，请关闭其他形状或材料网格的亚像素平均。");
        }
        if (RandomSeed != null && Media == null) throw new InvalidDataException("噪声种子须与介质一起设置。");
        if (AdditionalSources is { Length: < 1 or > 15 })
            throw new InvalidDataException("请设置 1 到 16 个光源。");
        foreach (var src in Sources(scene))
        {
            if (src?.Dipole is not { } d || !Enum.IsDefined(d.Axis) ||
                !double.IsFinite(d.XNm) || !double.IsFinite(d.YNm) || !double.IsFinite(d.ZNm) ||
                !(src.WavelengthNm >= NanoSpectrumSolver.FirstNm && src.WavelengthNm <= NanoSpectrumSolver.LastNm) ||
                src.GaussianWidthFs is double w && !NanoScene.Positive(w))
                throw new InvalidDataException("请检查光源分量、位置、波长和脉冲宽度。");
            src.Profile?.Validate();
            if (src.Profile is { Beam: not null } or { Amplitudes: not null } or { Current: not null })
            {
                if (SolveCw != null) throw new InvalidDataException("自定义源仅用于时域计算。");
                if (src.Profile.Current is { } samples && (VerifyMesh ||
                    Math.Abs(samples.HalfStepFs*2*299.792458-Math.Min(.4*scene.MeshStep,8)) > 1e-12))
                    throw new InvalidDataException("自定义电流须按当前网格的半时间步采样，请关闭双网格。");
            }
            if (src.Profile?.VacuumMode == true && (src.Profile is not { SizeXNm: > 0, SizeYNm: > 0, SizeZNm: 0 } ||
                d.Axis is not (NanoFieldComponent.Ex or NanoFieldComponent.Ey) || Radiation?.Ldos == true))
                throw new InvalidDataException("真空零级模式源须为 Ex 或 Ey 的 XY 面源，请关闭 LDOS。");
        }
        Boundaries?.Validate(this);
        SolveCw?.Validate(scene);
        if (Threads is < 1 or > 256) throw new InvalidDataException("计算线程数须为 1 到 256。");
        if (!NanoScene.Positive(SizeXNm, SizeYNm, SizeZNm))
            throw new InvalidDataException("请检查有限区域尺寸和偶极子的方向、坐标。");
        if (scene.FieldMonitor == null) throw new InvalidDataException("有限器件须启用场监视器。");
        if (scene.Solver != NanoSolver.Fdtd || scene.BlochBand != null || scene.Precision != null ||
            scene.CheckMesh || scene.AutoMesh || scene.IncidenceDegrees != 0 ||
            scene.AzimuthDegrees != 0 || scene.Monitors.Any(m => m.IsS))
            throw new InvalidDataException("有限器件使用手动网格和偶极子，请关闭周期求解及双网格选项。");
    }
}

public sealed record NanoFinitePlan(NanoMeshPlan Mesh, int Nx, int Ny, int Nz, double DtFs, int ObjectCount)
{
    public NanoFinitePlan? Refinement { get; internal init; }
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
        CancellationToken cancellation = default, IProgress<NanoFieldSlice>? live = null, int? threadCount = null) =>
        NanoFdtd.RunFinite(scene, progress, cancellation, live, threadCount: threadCount);
}

internal sealed partial class NanoFdtd
{
    internal static NanoFinitePlan PlanFinite(NanoScene scene)
    {
        var d = scene.Validate().Finite ?? throw new InvalidDataException("请先选择有限器件。");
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
        var sources = d.Sources(scene).ToArray();
        if (sources.Any(s => s.Profile?.EndFs == null && s.Profile?.Current == null && s.WidthNm < dt))
            throw new InvalidDataException("高斯脉冲宽度小于一个时间步，请增大宽度或细化网格。");
        if (h > NanoSpectrumSolver.FirstNm / 10d)
            throw new InvalidDataException("FDTD 网格过粗，无法解析结构或最短波长，请减小网格间距。");
        if (sources.Any(s => !double.IsFinite(s.WidthNm) || s.WidthNm / dt > 240000))
            throw new InvalidDataException("FDTD 时间步数超出上限，请检查网格和结构尺寸。");
        // bands.cpp::fields::last_source_time, src_time::last_time_max.
        double endTime = sources.Max(s => s.Pulse.LastTime) + scene.TimeWindowFs * (299.792458 / 1000);
        if (d.SolveCw is { } cw && x * y * z * 48 * (2 * cw.L + 5) > 64000000)
            throw new InvalidDataException("连续波求解工作区过大，请减小区域或降低 L。");
        if (d.SolveCw == null && endTime / (dt / 1000) > 240000)
            throw new InvalidDataException("FDTD 时间步数超出上限，请检查网格和结构尺寸。");
        int steps = d.SolveCw?.MaximumIterations ?? NanoMeepGaussian.StepsUntil(dt, endTime);
        if (x * y * z * steps > 12e9)
            throw new InvalidDataException("有限区域总更新次数超过 12,000,000,000，请缩小区域或缩短仿真时长。");
        var mesh = new NanoMeshPlan(h, h, h, h, steps)
        {
            PmlThicknessNm = depth, GaussianWidthFs = width / 299.792458
        };
        var plan = new NanoFinitePlan(mesh, (int)x, (int)y, (int)z, dt / 299.792458,
            scene.Structures.Sum(o => o.CountX * o.CountY * o.Parts().Count()));
        bool Inside(double a, double b, double c, double margin = 0) =>
            Math.Abs(a) + margin <= plan.HalfX && Math.Abs(b) + margin <= plan.HalfY && Math.Abs(c) + margin <= plan.HalfZ;
        if (sources.Any(s => !Inside(Math.Abs(s.Dipole.XNm) + (s.Profile?.SizeXNm ?? 0) / 2,
            Math.Abs(s.Dipole.YNm) + (s.Profile?.SizeYNm ?? 0) / 2,
            Math.Abs(s.Dipole.ZNm) + (s.Profile?.SizeZNm ?? 0) / 2, h)))
            throw new InvalidDataException("偶极子须在吸收层内侧，距离 PML 至少一个网格。");
        double Edge(double origin, double extent, NanoVertex[]? vertices, Func<NanoVertex, double> axis) =>
            vertices == null ? Math.Abs(origin) + extent / 2 : vertices.Max(v => Math.Abs(origin + axis(v)));
        if (d.IncludeSubstrate && !Inside(scene.BaseX / 2, scene.BaseY / 2, scene.Thickness) ||
            scene.Structures.Any(o => !Inside(Edge(o.X, o.SizeX, o.Vertices, v => v.X) + (o.CountX - 1) * o.PitchX / 2,
                Edge(o.Y, o.SizeY, o.Vertices, v => v.Y) + (o.CountY - 1) * o.PitchY / 2, Math.Abs(o.Z) + o.Height / 2)))
            throw new InvalidDataException("有限基底或阵列进入 PML，请增大区域或缩小结构。");
        long pixels = 0;
        foreach (var m in scene.Monitors)
        {
            double half = m.Plane switch { NanoFieldPlane.XY => plan.HalfZ, NanoFieldPlane.XZ => plan.HalfY, _ => plan.HalfX };
            if (m.Section == null && Math.Abs(m.OffsetNm) > half || m.Probe is { } p && !Inside(p.XNm, p.YNm, p.ZNm))
                throw new InvalidDataException("截面或时域探针须在有限区域的 PML 内侧。");
            var plane = FinitePlane(plan, m);
            pixels += (long)plane.Width * plane.Height;
        }
        if (pixels > 800000) throw new InvalidDataException("场监视器采样过多，请调整网格间距或截面。");
        d.Radiation?.Validate(scene, plan);
        if (d.VerifyMesh) plan = plan with { Refinement = PlanFinite(Refine(scene, plan)) };
        return plan;
    }

    // Keep the rounded physical volume and PML fixed across both runs.
    private static NanoScene Refine(NanoScene scene, NanoFinitePlan plan) => scene with
    {
        MeshStep = plan.Mesh.Step / 2,
        Pml = scene.Pml ?? new(plan.Mesh.PmlThicknessNm),
        Finite = scene.Finite! with
        {
            SizeXNm = plan.Nx * plan.Mesh.Step, SizeYNm = plan.Ny * plan.Mesh.Step,
            SizeZNm = plan.Nz * plan.Mesh.Step, VerifyMesh = false
        }
    };

    private static FieldGrid FinitePlane(NanoFinitePlan plan, NanoFieldMonitor monitor)
    {
        double h = plan.Mesh.Step;
        if (monitor.Section != null)
            return FieldGrid.Oblique(monitor, h, plan.HalfX, plan.HalfY, -plan.HalfZ, plan.HalfZ);
        int u = (int)Math.Floor((monitor.Plane == NanoFieldPlane.YZ ? plan.HalfY : plan.HalfX) / h);
        int v = (int)Math.Floor((monitor.Plane == NanoFieldPlane.XY ? plan.HalfY : plan.HalfZ) / h);
        return new(2 * u + 1, 2 * v + 1, -u * h, -v * h, h, h);
    }

    internal static NanoFieldSlice RunFinite(NanoScene scene, IProgress<NanoProgress>? progress, CancellationToken token,
        IProgress<NanoFieldSlice>? live, Action<int, Func<NanoFieldComponent, double, double, double, double>>? inspect = null,
        int? threadCount = null)
    {
        token.ThrowIfCancellationRequested();
        var plan = PlanFinite(scene);
        var sample = scene.Monitors.Select(m => FinitePlane(plan, m)).ToArray();
        int total = plan.Mesh.Steps + (plan.Refinement?.Mesh.Steps ?? 0);
        if (plan.Refinement is not { } fine)
            return new FiniteYee(scene, plan, token, threadCount).Run(scene, plan, progress, token, live, inspect, sample, 0, total);
        var coarse = new FiniteYee(scene, plan, token, threadCount).Run(scene, plan, progress, token, null, null, sample, 0, total);
        token.ThrowIfCancellationRequested();
        var refined = Refine(scene, plan);
        var result = new FiniteYee(refined, fine, token, threadCount).Run(refined, fine, progress, token, live, inspect, sample, plan.Mesh.Steps, total);
        token.ThrowIfCancellationRequested();
        return NanoFieldSlice.Group(coarse.AllFields().Zip(result.AllFields(), (a, b) => b with
        {
            FieldMesh = NanoFieldMeshReview.Compare(plan.Mesh.Step, a, b)
        }));
    }

    private sealed partial class FiniteYee
    {
        private readonly Grid _grid;
        private readonly int _row, _plane;
        private readonly double[][] _field, _flux, _u, _w;
        private readonly NanoMeepPml[][] _pml;
        private readonly DielectricMonitor _dielectric;
        private readonly Oscillator[] _poles;
        private readonly bool[] _periodic = new bool[3];
        private sealed record Injection(int Axis, int EmptyAxes, NanoMeepGaussian Pulse, FieldTap[] Taps)
        {
            internal bool Modal { get; init; }
        }
        private readonly Injection[] _electric, _magnetic;

        private int Index(int x, int y, int k) => k * _plane + y * _row + x;

        private readonly int _threads;
        internal FiniteYee(NanoScene scene, NanoFinitePlan plan, CancellationToken token, int? threadCount)
        {
            if (threadCount < 1) throw new ArgumentOutOfRangeException(nameof(threadCount));
            // A small grid can spend more time at barriers than in the loop.
            // Keep serial execution unless the caller requests parallelism.
            _threads = Math.Min(Math.Min(plan.Nz, Environment.ProcessorCount), threadCount ?? scene.Finite!.Threads ?? 1);
            var sources = scene.Finite!.Sources(scene).ToArray();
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
            if (scene.Finite.SolveCw != null)
                _cwInverse = Enumerable.Range(0, 3).Select(_ => Enumerable.Repeat(1d, length).ToArray()).ToArray();
            _dielectric = _cwInverse != null ? new(_cwInverse) : new(length, m.WavelengthNm);
            _pml = new NanoMeepPml[6][];
            int[] counts = [plan.Nx, plan.Ny, plan.Nz];
            for (int a = 0; a < 6; a++)
            {
                int d = a%3;
                var walls = scene.Finite.Boundaries;
                var lo = walls?.Low(d) ?? NanoWall.Pml;
                var hi = walls?.High(d) ?? NanoWall.Pml;
                _periodic[d] = lo == NanoWall.Periodic;
                if (d == 2) (lo,hi) = (hi,lo);
                _pml[a] = NanoMeepPml.Layers(counts[d] + 1,depth,h,dt,a >= 3,scene.Pml,
                    lo == NanoWall.Pml, hi == NanoWall.Pml);
            }
            var geometry = new NanoYeeGeometry(scene, h);
            IEnumerable<Injection> Build(NanoExcitation source)
            {
                var profile = source.Profile ?? new();
                NanoVector Position(int i, int axis)
                {
                    int a = axis%3;
                    bool magnetic = axis >= 3;
                    return new((i%_row - plan.Nx/2 + ((a == 0) != magnetic ? .5 : 0))*h-source.Dipole.XNm,
                        (i%_plane/_row - plan.Ny/2 + ((a == 1) != magnetic ? .5 : 0))*h-source.Dipole.YNm,
                        (plan.Nz/2 - i/_plane - ((a == 2) != magnetic ? .5 : 0))*h-source.Dipole.ZNm);
                }
                if (profile.Beam is { } beam)
                {
                    // sources.cpp::add_volume_source(gaussianbeam). The four
                    // equivalent currents each sample their own Yee lattice.
                    int normal = profile.SizeXNm == 0 ? 0 : profile.SizeYNm == 0 ? 1 : 2;
                    int a = (normal+1)%3, b = (normal+2)%3;
                    foreach (var (axis, field, sign) in new[] { (b, a+3, 1), (a, b+3, -1), (b+3, a, -1), (a+3, b, 1) })
                    {
                        var taps = VolumeSource(source.Dipole with { Axis = (NanoFieldComponent)axis }, h, profile);
                        for (int j = 0; j < taps.Length; j++)
                        {
                            if ((j & 1023) == 0) token.ThrowIfCancellationRequested();
                            var tap = taps[j];
                            var value = beam.Field(field, Position(tap.Index, axis), 1000/source.WavelengthNm);
                            taps[j] = tap with { Weight = sign*tap.Weight*value };
                        }
                        yield return new(axis, 1, source.Pulse, taps) { Modal = true };
                    }
                    yield break;
                }
                if (!profile.VacuumMode)
                {
                    int axis = (int)source.Dipole.Axis;
                    var taps = VolumeSource(source.Dipole, h, profile);
                    if (profile.Amplitudes is { } array)
                        for (int j = 0; j < taps.Length; j++)
                        {
                            var tap = taps[j];
                            taps[j] = tap with { Weight = tap.Weight*array.Amplitude(Position(tap.Index, axis), profile) };
                        }
                    yield return new(axis, 3 - profile.Dimensions, source.Pulse, taps)
                        { Modal = profile.Amplitudes != null };
                    yield break;
                }
                // mpb.cpp::add_eigenmode_source for normal +Z:
                // Kx=-Hy, Ky=Hx, Nx=Ey, Ny=-Ex.
                var mode = new VacuumMode(1000 / source.WavelengthNm, source.Dipole.ZNm / 1000,
                    profile.SizeXNm / 1000, profile.SizeYNm / 1000, source.Dipole.Axis == NanoFieldComponent.Ey);
                foreach (int axis in new[] { mode.E, mode.H })
                {
                    var dipole = source.Dipole with { Axis = (NanoFieldComponent)axis };
                    var taps = VolumeSource(dipole, h, profile);
                    for (int j = 0; j < taps.Length; j++)
                    {
                        var tap = taps[j];
                        double x = tap.Index % _row - plan.Nx / 2 + (mode.E == 0 ? .5 : 0);
                        double y = tap.Index % _plane / _row - plan.Ny / 2 + (mode.E == 1 ? .5 : 0);
                        double z = plan.Nz / 2 - tap.Index / _plane - (axis == mode.H ? .5 : 0);
                        if (geometry.Point(x, y, z) != null)
                            throw new InvalidDataException("模式源须位于真空中。");
                        var amplitude = mode.Amplitude(axis == mode.E ? mode.H : mode.E, z * h / 1000);
                        taps[j] = tap with { Weight = -mode.Sign * tap.Weight * amplitude };
                    }
                    yield return new(axis, 1, source.Pulse, taps) { Modal = true };
                }
            }
            var currents = sources.SelectMany(Build).ToArray();
            _electric = currents.Where(s => s.Axis < 3).ToArray();
            _magnetic = currents.Where(s => s.Axis >= 3).ToArray();
            var poles = new List<Oscillator>();
            if (scene.Finite.Media != null) InitializeMedia(scene.Finite, geometry, plan, scene.SubpixelInterfaces, token);
            _chi = _media == null ? scene.Finite.Nonlinearity : null;
            if (_chi != null) _nonlinear = new int[6][];
            for (int a = 0; a < 3; a++)
            {
                var magnetic = new List<int>();
                var sites = new List<int>[] { [], [], [], [] };
                for (int k = 0; k < plan.Nz; k++)
                for (int y = 0; y < plan.Ny; y++)
                for (int x = 0; x < plan.Nx; x++)
                {
                    int i = Index(x, y, k);
                    if ((x & 1023) == 0) token.ThrowIfCancellationRequested();
                    if (_chi != null && geometry.Point(x - plan.Nx / 2 + (a != 0 ? .5 : 0),
                        y - plan.Ny / 2 + (a != 1 ? .5 : 0), plan.Nz / 2 - k - (a != 2 ? .5 : 0)) == _chi.Material)
                        magnetic.Add(i);
                    if (geometry.Point(x - plan.Nx / 2 + (a == 0 ? .5 : 0),
                        y - plan.Ny / 2 + (a == 1 ? .5 : 0), plan.Nz / 2 - k - (a == 2 ? .5 : 0)) is not { } mat) continue;
                    if (_cwInverse != null)
                    {
                        _cwInverse[a][i] = 1 / scene.Finite.SolveCw!.Permittivity;
                        continue;
                    }
                    sites[(int)mat].Add(i);
                    _dielectric.Assign(a, i, 1, mat);
                }
                if (_chi != null)
                {
                    _nonlinear![a] = sites[(int)_chi.Material].ToArray();
                    _nonlinear[a+3] = magnetic.ToArray();
                }
                for (int j = 0; j < sites.Length; j++)
                {
                    if (sites[j].Count == 0 || _media?[j] != null) continue;
                    var indices = sites[j].ToArray();
                    foreach (var pole in Fits[j]) poles.Add(new(pole, dt, _field[a], indices));
                }
            }
            _poles = poles.ToArray();
        }

        // meep/vec.hpp::iyee_shift and loop_in_chunks.cpp::compute_boundary_weights.
        // Array z points down. As in ProbeStencil, Ez, Hx and Hy reverse sign.
        private FieldTap[] VolumeSource(NanoDipole source, double h, NanoSourceProfile profile)
        {
            var taps = new List<FieldTap>(8);
            double[] r = [source.XNm / h, source.YNm / h, -source.ZNm / h];
            int direction = (int)source.Axis % 3;
            for (int d = 0; d < 3; d++)
                if ((direction == d) != source.IsMagnetic) r[d] -= .5;
            bool reverse = (direction == 2) != source.IsMagnetic;
            var (sx, wx) = NanoSourceProfile.Boundary(r[0], profile.SizeXNm / h);
            var (sy, wy) = NanoSourceProfile.Boundary(r[1], profile.SizeYNm / h);
            var (sz, wz) = NanoSourceProfile.Boundary(r[2], profile.SizeZNm / h);
            for (int z = 0; z < wz.Length; z++)
            for (int y = 0; y < wy.Length; y++)
            for (int x = 0; x < wx.Length; x++)
            {
                double weight = wx[x] * wy[y] * wz[z] * profile.Amplitude;
                if (weight != 0) taps.Add(new(Index(sx + x + _grid.Nx / 2, sy + y + _grid.Ny / 2, sz + z + _grid.Top),
                    reverse ? -weight : weight));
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
            Action<int, Func<NanoFieldComponent, double, double, double, double>>? inspect, FieldGrid[] planes, int offset, int total)
        {
            var domain = scene.Finite!;
            var sources = domain.AdditionalSources == null ? null : domain.Sources(scene).ToArray();
            if (domain.SolveCw is { } settings)
                return SolveCw(scene, plan, settings, sources, progress, token, planes, offset, total);
            var recorders = scene.Monitors.Select((m, i) => new FieldRecorder(_grid, m, m.WavelengthNm, 0, Index,
                j => _field[(int)m.Component][j], i == 0 ? live : null, _dielectric, token, planes[i], default,
                domain.Dipole.Axis, domain.Source)).ToArray();
            int steps = plan.Mesh.Steps;
            var surface = domain.Radiation is { } aperture ? new SurfaceRecorder(this, scene, aperture, plan, token) : null;
            int interval = Math.Max(1, steps / 400);
            for (int step = 0; step < steps; step++)
            {
                token.ThrowIfCancellationRequested();
                if (step % interval == 0) progress?.Report(new(offset + step, total) { ElapsedFs = step * plan.DtFs });
                // step.cpp::fields::step: step_source(B) precedes update_eh(H).
                // The D current is sampled half a time step later than B.
                Advance(3);
                Inject(step, _magnetic, true);
                UpdateFields(3);
                if (_media != null) UpdateMedia(3);
                if (_chi != null) Nonlinear(3, _chi.HChi2, _chi.HChi3);
                foreach (var pole in _poles) pole.Prepare();
                Advance(0);
                Inject(step, _electric, false);
                UpdateFields(0);
                foreach (var pole in _poles) pole.Subtract();
                if (_media != null) UpdateMedia(0);
                if (_chi != null) Nonlinear(0, _chi.EChi2, _chi.EChi3);
                surface?.Record(step + 1);
                foreach (var recorder in recorders) recorder.Record(step + 1);
                inspect?.Invoke(step + 1, Read);
            }
            token.ThrowIfCancellationRequested();
            var result = NanoFieldSlice.Group(recorders.Select((r, index) =>
                r.Slice() with { MonitorIndex = index, Excitations = sources }));
            progress?.Report(new(offset + steps, total) { ElapsedFs = steps * plan.DtFs });
            return surface == null ? result : result with { Radiation = surface.Finish(token) };
        }

        private readonly NanoNonlinearity? _chi;
        private readonly int[][]? _nonlinear;
        // meep 1.25.0 update_eh.cpp and step_generic.cpp::calc_nonlinear_u.
        // f is D-P (or B) on material sites, before the nonlinear update.
        // Keep all three components unchanged until all factors are computed.
        private void Nonlinear(int group, double chi2, double chi3)
        {
            if (chi2 == 0 && chi3 == 0) return;
            int shift = group == 0 ? 1 : -1;
            // update_eh.cpp::s_ec, s_1, s_2 follow the stored Yee strides.
            // The half-cell z offset is already reflected with the grid.
            Span<int> strides = stackalloc int[] { shift, shift * _row, shift * _plane };
            for (int a = 0; a < 3; a++)
            {
                int b = (a + 1) % 3, c = (a + 2) % 3;
                var g = _field[group + a];
                var g1 = _field[group + b];
                var g2 = _field[group + c];
                int s = strides[a], s1 = strides[b], s2 = strides[c];
                foreach (int i in _nonlinear![group + a])
                {
                    double gs = g[i];
                    double g1s = g1[i] + g1[i+s] + g1[i-s1] + g1[i+s-s1];
                    double g2s = g2[i] + g2[i+s] + g2[i-s2] + g2[i+s-s2];
                    double sign = (a == 2) != (group == 3) ? -1 : 1;
                    double c2 = sign * gs * chi2;
                    double c3 = (gs * gs + .0625 * (g1s * g1s + g2s * g2s)) * chi3;
                    // chi1inv = 1 for the instantaneous response of the current fits.
                    _w[group + a][i] = gs * ((1 + c2 + 2 * c3) / (1 + 2 * c2 + 3 * c3));
                }
            }
            for (int a = group; a < group + 3; a++)
                foreach (int i in _nonlinear![a]) _field[a][i] = _w[a][i];
        }

        // step.cpp::fields_chunk::step_source, real non-integrated sources.
        private void Inject(int step, Injection[] sources, bool magnetic)
        {
            foreach (var src in sources)
            {
                if (src.Modal)
                {
                    double dt = _grid.Dt / 1000, t = step * dt + (magnetic ? 0 : .5 * dt);
                    var complexCurrent = src.Pulse.Current(t, dt);
                    double scale = Math.Pow(1000 / _grid.Mesh.Step, src.EmptyAxes);
                    foreach (var tap in src.Taps)
                        _flux[src.Axis][tap.Index] -= (complexCurrent * tap.Weight * scale).Real * dt
                            / (1 + (_cnd[src.Axis]?[tap.Index] ?? 0));
                    continue;
                }
                var current = src.Pulse.PointIncrement(step, _grid.Dt, _grid.Mesh.Step, magnetic, src.EmptyAxes);
                if (current == 0) continue;
                foreach (var tap in src.Taps)
                    _flux[src.Axis][tap.Index] += tap.Weight.Real * current / (1 + (_cnd[src.Axis]?[tap.Index] ?? 0));
            }
        }

        // step_db.cpp::step_db and step_generic.cpp::step_curl. For each
        // component use both transverse directions, including at corners.
        // No k-point: omit all vertices on either metal face, not half-edges.
        private void Advance(int group)
        {
            int depth = _grid.Nz - 1;
            if (_threads == 1) AdvanceSlab(group, 0, depth);
            else Parallel.For(0, _threads, j => AdvanceSlab(group, j * depth / _threads, (j + 1) * depth / _threads));
        }

        // meep/vec.hpp::PLOOP_OVER_IVECS. Each worker owns disjoint
        // planes and reads the opposite group, with a barrier before sources.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void AdvanceSlab(int group, int first, int last)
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
                var conductivity = _cnd[group + axis];
                var fcnd = _fcnd[group + axis];
                int da = magnetic ? strides[a] : -strides[a];
                int db = magnetic ? strides[b] : -strides[b];
                int x0 = !_periodic[0] && (axis == 0) == magnetic ? 1 : 0;
                int y0 = !_periodic[1] && (axis == 1) == magnetic ? 1 : 0;
                int k0 = !_periodic[2] && (axis == 2) == magnetic ? 1 : 0;
                // boundaries.cpp::locate_point_in_user_volume and
                // step_boundaries. With k=0 the translated value has unit
                // phase. Alias the opposite Yee site on the single grid.
                int na = a == 0 ? _grid.Nx : a == 1 ? _grid.Ny : _grid.Nz-1;
                int nb = b == 0 ? _grid.Nx : b == 1 ? _grid.Ny : _grid.Nz-1;
                int edgeA = !_periodic[a] ? -1 : magnetic ? na-1 : 0;
                int edgeB = !_periodic[b] ? -1 : magnetic ? nb-1 : 0;
                bool wrap = edgeA >= 0 || edgeB >= 0;
                for (int k = Math.Max(first, k0); k < last; k++)
                for (int y = y0; y < _grid.Ny; y++)
                {
                    var py = _pml[group + 1][y];
                    var pz = _pml[group + 2][k];
                    for (int x = x0, i = Index(x0, y, k); x < _grid.Nx; x++, i++)
                    {
                        var px = _pml[group][x];
                        var p = a == 0 ? px : a == 1 ? py : pz;
                        var q = b == 0 ? px : b == 1 ? py : pz;
                        int ia = i+da, ib = i+db;
                        if (wrap)
                        {
                            if ((a == 0 ? x : a == 1 ? y : k) == edgeA) ia -= da*na;
                            if ((b == 0 ? x : b == 1 ? y : k) == edgeB) ib -= db*nb;
                        }
                        double curl = magnetic ? g1[ia]-g1[i]+g2[i]-g2[ib] : g1[i]-g1[ia]+g2[ib]-g2[i];
                        double old = u[i];
                        double increment = scale * curl;
                        if (conductivity != null)
                        {
                            // step_generic.cpp::step_curl with conductivity and PML.
                            double c = conductivity[i], before = fcnd![i];
                            fcnd[i] = ((1 - c) * before + increment) * (1 / (1 + c));
                            increment = fcnd[i] - before;
                        }
                        u[i] = ((p.Kappa - p.Sigma) * old + increment) * (1 / (p.Kappa + p.Sigma));
                        f[i] = (1 / (q.Kappa + q.Sigma)) * ((q.Kappa - q.Sigma) * f[i] + u[i] - old);
                    }
                }
            }
        }

        // step_generic.cpp::step_update_EDHB with isotropic high-frequency
        // epsilon and mu of one. The longitudinal W sees the other half-grid.
        private void UpdateFields(int group)
        {
            int depth = _grid.Nz - 1;
            if (_threads == 1) UpdateSlab(group, 0, depth);
            else Parallel.For(0, _threads, j => UpdateSlab(group, j * depth / _threads, (j + 1) * depth / _threads));
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void UpdateSlab(int group, int first, int last)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                int component = group + axis;
                var f = _field[component];
                var w = _w[component];
                var flux = _flux[component];
                var layers = _pml[component];
                for (int k = first; k < last; k++)
                for (int y = 0; y < _grid.Ny; y++)
                for (int x = 0, i = Index(0, y, k); x < _grid.Nx; x++, i++)
                {
                    var p = layers[axis == 0 ? x : axis == 1 ? y : k];
                    double previous = w[i];
                    w[i] = group == 0 && _cwInverse != null ? flux[i] * _cwInverse[axis][i] : flux[i];
                    if (_cwInverse == null && p.KappaW == 1 && p.SigmaW == 0) f[i] = w[i];
                    else f[i] += (p.KappaW + p.SigmaW) * w[i] - (p.KappaW - p.SigmaW) * previous;
                }
            }
        }
    }
}
