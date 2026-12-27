using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

public readonly record struct NanoMeshPlan(double Step, double Target, double Dx, double Dy, int Steps)
{
    public bool Limited => Step > Target;
    public double? CoarseStep { get; internal init; }
}

internal sealed partial class NanoFdtd
{
    internal sealed record Grid(NanoMeshPlan Mesh, int Nx, int Ny, int Nz, int Source, int Front, int Back,
        int Pml, int Top, int Bottom, double Dt, List<(int M, int N)> Orders);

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
        nx >= 4 && nx % 2 == 0 && cell.Scene.Incident.X == 0 && cell.Objects.All(o => o.X == 0);

    // Equivalent encodings of a periodic spacing can straddle an integer
    // cell count. An extra transverse row changes both the sampling lattice
    // and its mirror planes. Snap only roundoff, never a physical offset.
    private static double GridCount(double length, double step)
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
        if (scene.AutoMesh && step * 2 <= PeriodicSpacing(cell, scene.MeshStep))
        {
            // An earlier grid may have failed the source separation or feature checks.
            try
            {
                coarse = PlanSingle(new NanoUnitCell(scene with { AutoMesh = false, MeshStep = step * 2 }));
            }
            catch (InvalidDataException) { /* try finer spacing below */ }
        }
        if (coarse == fine)
        {
            try
            {
                fine = PlanSingle(new NanoUnitCell(scene with { AutoMesh = false, MeshStep = step / 2 }));
                fine = fine with { Mesh = fine.Mesh with { Target = primary.Mesh.Target } };
            }
            catch (InvalidDataException) when (scene.UsesBloch)
            {
                // A resolved input spacing may not fit another factor of two.
                // Keep that spacing for the actual result and require a valid
                // 2h control. Never test against an arbitrarily close mesh.
                coarse = PlanSingle(new NanoUnitCell(scene with { AutoMesh = false, MeshStep = step * 2 }));
            }
        }
        // Threshold settling can extend either record. Hold the sampling
        // duration fixed across space refinements (within one time step).
        static double Window(Grid g) => g.Mesh.Steps * g.Dt - FlightAllowance(g.Back, g.Source, g.Mesh.Step);
        double duration = Math.Max(Window(fine), Window(coarse));
        Grid Extend(Grid g) => duration - Window(g) <= g.Dt ? g : SizeGrid(cell, g.Mesh.Step, g.Mesh.Target, duration);
        fine = Extend(fine);
        coarse = Extend(coarse);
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
            if (!coarse && !crowded)
            {
                if (dz <= target) return candidate;
                feasible = candidate;
            }
            else if (!s.AutoMesh || s.MonitorZ <= cell.Interfaces[0] || s.SourceZ <= s.MonitorZ)
            {
                if (coarse) throw new InvalidDataException("FDTD 网格过粗，无法解析结构或最短波长，请减小网格间距。");
                throw new InvalidDataException("FDTD 光源应在反射监视面上方，监视面应高于结构，间隔至少两个网格。");
            }
            dz *= .5;
        }
    }

    // Peak extra cell length for the quartic real stretch in the z absorber (nm).
    private const double StretchLength = 960;
    private static double FlightAllowance(int back, int source, double dz) => 8 * (back - source) * dz;

    private static Grid SizeGrid(NanoUnitCell cell, double dz, double target, double minimumWindow = 0)
    {
        var s = cell.Scene;
        var incident = s.Incident;
        double Rows(double length) => Math.Ceiling(!s.UsesBloch ? length / dz : GridCount(length, dz));
        double nx = cell.UniformX ? 1 : Rows(cell.X);
        double ny = cell.UniformY ? 1 : Rows(cell.Y);
        double dx = cell.UniformX ? dz : cell.X / nx;
        double dy = cell.UniformY ? dz : cell.Y / ny;
        var orders = TraceOrders((int)nx, (int)ny, dx, dy, incident);
        bool bloch = s.UsesBloch;
        bool stretch = !bloch && s.IncidenceDegrees != 0 && orders.Count > 1;
        // Attenuation through a stretched z layer scales with normal
        // wavenumber. Extend the absorber at high tilt without stiffening it.
        double pml = Math.Ceiling((stretch ? 2 : 1) * Pml * Math.Max(1, .85 / incident.Normal));
        if (bloch) pml = Math.Max(pml, Math.Ceiling(480 / dz));
        double padding = Math.Max(8, Math.Ceiling(s.Margin / dz));
        double top = Math.Ceiling(s.SourceZ / dz) + pml + padding;
        double bottom = Math.Ceiling(-cell.Interfaces[^1] / dz) + top;
        double nz = bottom + 2 * padding + pml + 2;
        // Count the two bounding vertices as well as the interior sites.
        // The monitor still projects over the entire period below.
        double rows = bloch && nx <= int.MaxValue && CanFoldX(cell, (int)nx) ? nx / 2 + 1 : nx;
        if (rows * ny * nz > 800000 || nz > 10000)
            throw new InvalidDataException("FDTD 网格超出本机计算上限，请调整网格间距或仿真区域。");
        int source = (int)top - (int)Math.Ceiling(s.SourceZ / dz);
        int front = (int)top - (int)Math.Ceiling(s.MonitorZ / dz);
        int back = (int)(bottom + padding);
        // Courant bound with extra headroom for the highest Lorentz frequency.
        double dt = Math.Min(8, .85 / Math.Sqrt(1 / (dx * dx) + 1 / (dy * dy) + 1 / (dz * dz) + .0025));
        // Reference and specimen must use exactly the same step, including
        // the transverse resolution of the specimen in the CFL estimate.
        if (bloch)
            dt = .4 * Math.Min(dz, Math.Min(dx, dy));
        else if (s.IncidenceDegrees != 0)
            dt = Oblique.TimeStep(incident, cell.UniformX ? 0 : 1 / dx, cell.UniformY ? 0 : 1 / dy, 1 / dz);
        // Allow propagation to the lower monitor in addition to the sampling window.
        double flight = FlightAllowance(back, source, dz);
        double duration = Math.Max(299.792458 * s.TimeWindowFs, minimumWindow) + flight;
        if (stretch && orders.Any(o =>
        {
            double x = incident.X + o.M * LastNm / (nx * dx);
            double y = incident.Y + o.N * LastNm / (ny * dy);
            return !NanoDirection.Propagates(x * x + y * y);
        }))
        {
            // A threshold order can persist long beyond the axial flight.
            // Use one stretched-layer transit as a settling heuristic. Integral
            // of u^4 is 1/5; near cutoff the numerical normal velocity scales
            // as dz/lambda. Never shorten the requested record or exceed the
            // existing work limits to extend it. Check convergence separately.
            double depth = pml * StretchLength / 5;
            double settle = depth * PulseWavelength / (2 * dz);
            double available = Math.Floor(Math.Min(240000, 12e9 / (nx * ny * nz))) * dt;
            duration = Math.Max(duration, Math.Min(flight + settle, available));
        }
        if (duration / dt > (s.IncidenceDegrees == 0 ? 80000 : 240000) || rows * ny * nz * duration / dt > 12e9)
        {
            if (s.IncidenceDegrees != 0)
                throw new InvalidDataException("斜入射 FDTD 时间步数超出上限，请减小入射角、缩短采样时长或调整网格。");
            throw new InvalidDataException("FDTD 时间步数超出上限，请检查网格和结构尺寸。");
        }
        int steps = (int)Math.Ceiling(duration / dt);
        int count = (steps + Stride - 1) / Stride;
        if ((long)orders.Count * count > 300000 || orders.Count * nx * ny * count > 150000000)
            throw new InvalidDataException("FDTD 监视面采样量过大，请检查周期和网格间距。");
        return new(new(dz, target, dx, dy, steps), (int)nx, (int)ny, (int)nz, source, front, back,
            (int)pml, (int)top, (int)bottom, dt, orders);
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
