using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

public readonly record struct NanoMeshPlan(double Step, double Target, double Dx, double Dy, int Steps)
{
    public bool Limited => Step > Target;
    public double? CoarseStep { get; internal init; }
    public double PmlThicknessNm { get; internal init; }
    public double GaussianWidthFs { get; internal init; }
}

internal sealed partial class NanoFdtd
{
    internal sealed record Grid(NanoMeshPlan Mesh, int Nx, int Ny, int Nz, int Source, int Front, int Back,
        int Pml, int Top, int Bottom, double Dt, List<(int M, int N)> Orders)
    {
        // Fraction of the delta sheet on the second tangential E plane.
        internal double SourceFraction { get; init; }
        internal bool OpenBoundaries { get; init; }
        internal double FrontFraction { get; init; }
        internal double BackFraction { get; init; }
        // A nonzero width selects a dispersive, fixed-angle pulse.
        internal double PulseWidthNm { get; init; }
        internal double? CustomWidthNm { get; init; }
        internal int AirSteps { get; init; }
        internal double TangentialOffset { get; init; }
        internal double DelayNm { get; init; }
    }

    private static double OpticalStep(NanoUnitCell cell)
    {
        var media = cell.Objects.Select(o => o.Material).Append(cell.Scene.BaseMaterial).Distinct().ToArray();
        if (cell.Scene.Precision is { } band)
        {
            // Relative error in the axial Yee difference symbol is
            // 1-sinc(pi/N) ~ 0.001 at 40 cells per material wavelength.
            // This only selects a target. The independent 2h check still applies.
            return Enumerable.Range(0, band.Count).Select(band.At).Min(nm => nm /
                (40 * media.Max(m => Complex.Sqrt(NanoOpticalConstants.Permittivity(m, nm)).Real)));
        }
        double index = media.Max(material => Complex.Sqrt(NanoOpticalConstants.Permittivity(material, FirstNm)).Real);
        return FirstNm / (12 * index);
    }

    // Sampling targets are heuristics, not a grid-convergence test. Halving preserves
    // z interfaces already on mesh planes and a user-specified maximum spacing.
    private static double TargetStep(NanoUnitCell cell)
    {
        double target = Math.Min(OpticalStep(cell), cell.Scene.Thickness / 4);
        foreach (var o in cell.Objects)
        {
            target = Math.Min(target, o.Height / 4);
            foreach (var (size, pitch) in new[] { (o.SizeX, cell.X), (o.SizeY, cell.Y) })
            {
                if (o.Shape == NanoShape.Box && size == pitch) continue;
                target = Math.Min(target, size / (o.Shape == NanoShape.Cylinder ? 16 : 6));
                if (pitch > size) target = Math.Min(target, (pitch - size) / 4);
            }
        }
        return target;
    }

    internal static Grid Plan(NanoUnitCell cell) => PlanPair(cell).Fine;

    private static bool CanFoldX(NanoUnitCell cell, int nx) =>
        cell.UseXMirror && nx >= 4 && nx % 2 == 0 && cell.Scene.Incident.X == 0 && cell.Objects.All(o => o.X == 0);

    // Equivalent encodings of a periodic spacing can straddle an integer
    // cell count. An extra transverse row changes both the sampling lattice
    // and its mirror planes. Snap only roundoff, never a physical offset.
    internal static double GridCount(double length, double step)
    {
        double count = length / step;
        double nearest = Math.Round(count);
        return nearest >= 1 && Math.Abs(count - nearest) <= 4 * (Math.BitIncrement(nearest) - nearest)
            ? nearest : count;
    }

    private static double PeriodicSpacing(NanoUnitCell cell, double step)
    {
        if (!cell.Scene.UsesBloch) return step;
        if (!cell.UniformX)
        {
            double n = GridCount(cell.X, step);
            if (double.IsInteger(n)) return cell.X / n;
        }
        if (!cell.UniformY)
        {
            double n = GridCount(cell.Y, step);
            if (double.IsInteger(n)) return cell.Y / n;
        }
        return step;
    }

    // Reuse the last automatic refinement when possible. Otherwise compare
    // the requested spacing with half that spacing, with identical limits.
    internal static (Grid Fine, Grid? Coarse) PlanPair(NanoUnitCell cell)
    {
        var primary = PlanSingle(cell);
        var scene = cell.Scene;
        if (!scene.CheckMesh && scene.Precision == null) return (primary, null);
        double step = primary.Mesh.Step;
        Grid fine = primary, coarse = primary;
        Grid FixedGrid(double spacing) => PlanSingle(new NanoUnitCell(scene with { AutoMesh = false, MeshStep = spacing })
        {
            UseXMirror = cell.UseXMirror, ForceComplexFields = cell.ForceComplexFields
        });
        if (scene.AutoMesh && step * 2 <= PeriodicSpacing(cell, scene.MeshStep))
        {
            // An earlier grid may have failed the source separation or feature checks.
            try
            {
                coarse = FixedGrid(step * 2);
            }
            catch (InvalidDataException) { /* try finer spacing below */ }
        }
        if (coarse == fine)
        {
            try
            {
                fine = FixedGrid(step / 2);
                fine = fine with { Mesh = fine.Mesh with { Target = primary.Mesh.Target } };
            }
            catch (InvalidDataException) when (scene.UsesBloch)
            {
                // A resolved input spacing may not fit another factor of two.
                // Keep that spacing for the actual result and require a valid
                // 2h control. Never test against an arbitrarily close mesh.
                coarse = FixedGrid(step * 2);
            }
        }
        return (fine with { Mesh = fine.Mesh with { CoarseStep = coarse.Mesh.Step } }, coarse);
    }

    private static Grid PlanSingle(NanoUnitCell cell)
    {
        var s = cell.Scene;
        double dz = PeriodicSpacing(cell, s.MeshStep);
        if (dz > FirstNm / 10d)
            throw new InvalidDataException("FDTD 网格过粗，无法解析结构或最短波长，请减小网格间距。");
        double target = s.AutoMesh ? TargetStep(cell) : dz;
        Grid? feasible = null;
        while (true)
        {
            Grid candidate;
            try
            {
                candidate = SizeGrid(cell, dz, target);
            }
            catch (InvalidDataException) when (feasible != null)
            {
                // Only resource constraints in SizeGrid may end refinement early.
                return feasible;
            }
            bool coarse = s.Thickness < dz || cell.Objects.Any(o => Math.Min(o.Height, Math.Min(o.SizeX, o.SizeY)) < dz);
            bool crowded = s.MonitorZ < cell.Interfaces[0] + 2 * dz || s.SourceZ < s.MonitorZ + 2 * dz;
            // structure.cpp::pml_x rounds to a half cell. Refine an inactive
            // custom layer on auto meshes, or report it on a fixed mesh.
            bool thinPml = s.Pml is { } pml && pml.ThicknessNm * (2 / dz) < .5;
            bool shortPulse = candidate.CustomWidthNm < candidate.Dt;
            if (!coarse && !crowded && !thinPml && !shortPulse)
            {
                if (dz <= target) return candidate;
                feasible = candidate;
            }
            else if (!s.AutoMesh || s.MonitorZ <= cell.Interfaces[0] || s.SourceZ <= s.MonitorZ)
            {
                if (shortPulse) throw new InvalidDataException("高斯脉冲宽度小于一个时间步，请增大宽度或细化网格。");
                if (thinPml) throw new InvalidDataException("PML 太薄，当前网格无法采样。请增大厚度或减小网格间距。");
                if (coarse) throw new InvalidDataException("FDTD 网格过粗，无法解析结构或最短波长，请减小网格间距。");
                throw new InvalidDataException("FDTD 光源应在反射监视面上方，监视面应高于结构，间隔至少两个网格。");
            }
            dz *= .5;
        }
    }

    private static Grid SizeGrid(NanoUnitCell cell, double dz, double target)
    {
        var s = cell.Scene;
        var incident = s.Incident;
        double Rows(double length) => Math.Ceiling(GridCount(length, dz));
        double nx = cell.UniformX ? 1 : Rows(cell.X);
        double ny = cell.UniformY ? 1 : Rows(cell.Y);
        double dx = cell.UniformX ? dz : cell.X / nx;
        double dy = cell.UniformY ? dz : cell.Y / ny;
        var orders = TraceOrders((int)nx, (int)ny, dx, dy, incident);
        bool frequencyMaterial = s.UsesFrequencyMaterial;
        bool pulse = !frequencyMaterial && s.IncidenceDegrees != 0;
        // Allocate whole cells for a physical PML, but sample the requested
        // thickness. Without an override, preserve each reference grid.
        double pml = s.Pml is { } customPml ? Rows(customPml.ThicknessNm) : frequencyMaterial
            ? Math.Max(Math.Ceiling(Pml * Math.Max(1, .85 / incident.Normal)), Math.Ceiling(480 / dz))
            : Pml;
        double padding = Math.Max(8, Math.Ceiling(s.Margin / dz));
        double top = Math.Ceiling(s.SourceZ / dz) + pml + padding;
        double bottom = Math.Ceiling(-cell.Interfaces[^1] / dz) + top;
        double nz = bottom + 2 * padding + pml + 2;
        // The aligned fixed-angle lattice has N intervals, with one
        // duplicate Z vertex. grid_volume::icenter rounds down to a whole
        // Yee site so the high end has the extra cell when N is odd.
        int odd = (int)(nz % 2);
        int shift = pulse ? odd : 0;
        double offset = frequencyMaterial ? 0 : pulse ? .5 : .5 * (1 - odd);
        if (!frequencyMaterial) nz++;
        // Count the two bounding vertices as well as the interior sites.
        // The monitor still projects over the entire period below.
        double rows = frequencyMaterial && nx <= int.MaxValue && CanFoldX(cell, (int)nx) ? nx / 2 + 1 : nx;
        if (rows * ny * nz > 800000 || nz > 10000)
            throw new InvalidDataException("FDTD 网格超出本机计算上限，请调整网格间距或仿真区域。");
        int source = (int)top - (int)Math.Ceiling(s.SourceZ / dz);
        int back = (int)(bottom + padding);
        // Courant bound with extra headroom for the highest Lorentz frequency.
        double dt = Math.Min(8, .85 / Math.Sqrt(1 / (dx * dx) + 1 / (dy * dy) + 1 / (dz * dz) + .0025));
        // Reference and specimen must use exactly the same step, including
        // the transverse resolution of the specimen in the CFL estimate.
        if (frequencyMaterial) dt = .4 * Math.Min(dz, Math.Min(dx, dy));
        // ObliqueInputs.MeepOblique: use a separate fixed transverse k for
        // each wavelength, with the Gaussian delay included exactly once.
        double? custom = s.GaussianWidthFs * 299.792458;
        double width = pulse ? custom ?? (Math.Abs(s.IncidenceDegrees) >= 55 ? 4500 : 1600) : 0;
        // Existing projects use their archived run-until settings. Explicit
        // widths use Scheme run-sources+ for both air and sample. The last
        // source time depends on width and cutoff only, not carrier frequency.
        double delay = custom is { } w ? 1000 * new NanoMeepGaussian(0, w).LastTime :
            8 * (back - source) * dz + (pulse ? 6 * (width - 500) : 0);
        double duration = 299.792458 * s.TimeWindowFs + delay;
        if (duration / dt > (s.IncidenceDegrees == 0 ? 80000 : 240000) || rows * ny * nz * duration / dt > 12e9)
        {
            if (s.IncidenceDegrees != 0)
                throw new InvalidDataException("斜入射 FDTD 时间步数超出上限，请减小入射角、缩短采样时长或调整网格。");
            throw new InvalidDataException("FDTD 时间步数超出上限，请检查网格和结构尺寸。");
        }
        int steps = custom.HasValue ? NanoMeepGaussian.StepsUntil(dt, delay / 1000 + s.TimeWindowFs * (299.792458 / 1000)) :
            (int)Math.Ceiling(duration / dt);
        if (!s.UsesBloch && ((long)orders.Count * steps > 300000 || orders.Count * nx * ny * steps > 150000000))
            throw new InvalidDataException("FDTD 监视面采样量过大，请检查周期和网格间距。");
        // Convert all user positions from substrate coordinates to Yee
        // indices. A fractional source and monitor retain both neighbours.
        double location = top + shift - offset;
        double src = location - s.SourceZ / dz;
        double monitor = location - s.MonitorZ / dz;
        double rear = frequencyMaterial ? back : back + shift + .25 - offset;
        var mesh = new NanoMeshPlan(dz, target, dx, dy, steps)
        {
            PmlThicknessNm = s.Pml?.ThicknessNm ?? pml * dz,
            GaussianWidthFs = s.GaussianWidthFs ??
                (pulse ? width : frequencyMaterial ? Math.Min(3200, steps * dt / 24) : 500) / 299.792458
        };
        return new(mesh, (int)nx, (int)ny, (int)nz,
            (int)src, (int)monitor, (int)rear, (int)pml,
            (int)top + shift, (int)bottom + shift, dt, orders)
        {
            SourceFraction = src - (int)src,
            FrontFraction = monitor - (int)monitor,
            BackFraction = rear - (int)rear,
            TangentialOffset = offset,
            PulseWidthNm = width,
            CustomWidthNm = custom,
            DelayNm = delay,
            AirSteps = frequencyMaterial ? 0 : custom.HasValue ? steps : (int)Math.Ceiling((pulse ? 12 * width + 16000 : 14000) / dt)
        };
    }

    private static List<(int M, int N)> TraceOrders(int nx, int ny, double dx, double dy, NanoDirection incident)
    {
        // Include a guard band for numerical dispersion at the shortest wavelength.
        // Evanescent harmonics have zero real normal Poynting flux in air.
        double limit = FirstNm * .96;
        int mx = nx == 1 ? 0 : (int)((1 + Math.Abs(incident.X)) * nx * dx / limit);
        int my = ny == 1 ? 0 : (int)((1 + Math.Abs(incident.Y)) * ny * dy / limit);
        var traces = new List<(int, int)>();
        for (int m = -mx; m <= mx; m++)
            for (int n = -my; n <= my; n++)
            {
                double a = incident.X + limit * m / (nx * dx), b = incident.Y + limit * n / (ny * dy);
                if (a * a + b * b > 1) continue;
                if (traces.Count >= 300000)
                    throw new InvalidDataException("FDTD 监视面采样量过大，请检查周期和网格间距。");
                traces.Add((m, n));
            }
        return traces;
    }
}
