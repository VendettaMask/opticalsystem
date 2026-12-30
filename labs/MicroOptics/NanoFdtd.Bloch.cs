// Contains portions ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    private sealed partial class BlochYee
    {
        private readonly record struct PortOrder(int M, int N, NanoDirection Ray);

        private readonly record struct BlochPorts(DftPlane Front, DftPlane Back);

        private (int Index, FieldRecorder Recorder)[]? _recorders;

        private sealed class FluxMonitor(int plane, double fraction, int size)
        {
            internal readonly int Plane = plane;
            internal readonly double Fraction = fraction;
            internal readonly Fields[] First = new Fields[size];
            internal readonly Fields[]? Second = fraction == 0 ? null : new Fields[size];

            internal DftPlane At(int j) => new(First[j], Second?[j] ?? default, Fraction);
        }

        private IEnumerable<BlochPorts[]> Run(NanoDirection ray, bool s, double azimuth, PortOrder[] orders, int[] checkpoints,
            Action<int>? progress, CancellationToken token)
        {
            var (sin, cos) = double.SinCosPi(azimuth / 180);
            double ax = _omega * ray.X * _grid.Mesh.Dx, ay = _omega * ray.Y * _grid.Mesh.Dy;
            int size = _nx * _ny;
            var sourceX = new Complex[size];
            var sourceY = new Complex[size];
            for (int j = 0; j < size; j++)
            {
                double angle = ax * (j % _nx) + ay * (j / _nx);
                sourceX[j] = (s ? -sin : cos) * Phase(angle + .5 * ax);
                sourceY[j] = (s ? cos : sin) * Phase(angle + .5 * ay);
            }

            // A sheet of electric current from the discrete derivative of a
            // Gaussian dipole. A manual width keeps the same source for
            // both meshes and both the empty and the patterned cell.
            double dt = _grid.Dt, width = _grid.CustomWidthNm ?? (_grid.PulseWidthNm > 0
                ? _grid.PulseWidthNm : Math.Min(3200, _grid.Mesh.Steps * dt / 24));
            var source = new NanoMeepGaussian(_omega, width);
            // scheme/meep.scm.in::init-fields selects use-real-fields at
            // zero k for our Cartesian sources and real mirror phases.
            // step.cpp::step_source then injects only Re(current).
            // Scheme add-flux calls the scalar volume-list overload. In 1.25
            // it forwards (true,true,0) to (decimation,use_symmetry,centered_grid).
            double dftScale = (dt / 1000) / Math.Sqrt(2 * Math.PI);
            var front = _frontFlux;
            var back = _backFlux;
            var offset = Phase(-.5 * _omega * dt);
            int check = 0;
            int last = _grid.Nz - 2;
            for (int step = 0; step < checkpoints[^1]; step++)
            {
                if ((step & 31) == 0)
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Invoke(step);
                }
                var e = dftScale * Phase(_omega * ((step + 1) * dt));
                var h = e * offset;
                var current = source.SheetIncrement(step, dt, _grid.Mesh.Step);
                if (_realFields) current = current.Real;
                // H[last] needs the old E[0] and supplies the new D[0].
                // Close the periodic seam before the forward sweep. The
                // remaining H[k] only need E[k] and E[k+1] from the old step.
                Curl(last, true);
                for (int k = 0; k <= last; k++)
                {
                    if (k != last) Curl(k, true);
                    AdvanceD(k);
                    // src_vol_chunkloop and compute_boundary_weights for a
                    // zero-thickness source between two tangential E planes.
                    if ((uint)(k - _grid.Source) <= 1 && current != Complex.Zero)
                    {
                        double weight = k == _grid.Source ? 1 - _grid.SourceFraction : _grid.SourceFraction;
                        var pulse = weight * current;
                        if (pulse != Complex.Zero)
                            for (int j = 0; j < size; j++)
                            {
                                int i = Index(j % _nx, j / _nx, k);
                                _ex[i] += Pair(pulse * sourceX[j]);
                                _ey[i] += Pair(pulse * sourceY[j]);
                            }
                    }
                    if (!Vacuum(k)) Electric(k);
                    if ((uint)(k - front.Plane) <= 1) Accumulate(k, front, e, h);
                    if ((uint)(k - back.Plane) <= 1) Accumulate(k, back, e, h);
                }
                if (_recorders != null)
                    foreach (var (_, recorder) in _recorders) recorder.Record(step + 1);
                if (step + 1 == checkpoints[check])
                {
                    check++;
                    yield return Project();
                }
            }

            BlochPorts[] Project()
            {
                return orders.Select(o =>
                {
                    token.ThrowIfCancellationRequested();
                    double x = _omega * o.Ray.X * _grid.Mesh.Dx, y = _omega * o.Ray.Y * _grid.Mesh.Dy;
                    // Uncentered Ex,Hy share the x half-edge and Ey,Hx the y
                    // half-edge. Remove only the corresponding Bloch phases.
                    int area = _periodX * _ny;
                    var a = Phase(-x / 2) / area;
                    var b = Phase(-y / 2) / area;
                    Fields Field(Fields[] data)
                    {
                        Complex ex = 0, ey = 0, hx = 0, hy = 0;
                        // Expand only the integrated ports. A reflected half-edge
                        // maps to N-1-x, a whole Yee vertex maps to N-x.
                        for (int j = 0; j < area; j++)
                        {
                            int col = j % _periodX, row = j / _periodX;
                            var factor = Phase(-x * col - y * row);
                            bool half = _parity != 0 && col >= _nx - 1, whole = col >= _nx;
                            var u = data[row * _nx + (half ? _periodX - 1 - col : col)];
                            var v = data[row * _nx + (whole ? _periodX - col : col)];
                            var f = half ? -_parity * factor : factor;
                            var g = whole ? _parity * factor : factor;
                            ex += u.Ex * f;
                            ey += v.Ey * g;
                            hx += v.Hx * g;
                            hy += u.Hy * f;
                        }
                        return new(a * ex, b * ey, b * hx, a * hy);
                    }
                    DftPlane Read(FluxMonitor monitor) => new(Field(monitor.First),
                        monitor.Second == null ? default : Field(monitor.Second), monitor.Fraction);
                    return new BlochPorts(Read(front), Read(back));
                }).ToArray();
            }
        }

        private void Accumulate(int k, FluxMonitor monitor, Complex e, Complex h)
        {
            bool first = k == monitor.Plane;
            var port = first ? monitor.First : monitor.Second;
            if (port == null) return;
            // compute_boundary_weights: pair the two E sites bracketing
            // the plane with the two bracketing H sites. A plane exactly
            // on an H site shares that sample. At an exact E site use the
            // adjacent half-edge average, avoiding unequal array lengths.
            double f = monitor.Fraction;
            int offset = MagneticNeighbour(f, first, _plane);
            int j = 0;
            for (int y = 0; y < _ny; y++)
                for (int i = Index(0, y, k), end = i + _nx; i < end; i++, j++)
                {
                    var p = port[j];
                    var hx = f == 0 ? .5 * (_hx[i] + _hx[i - _plane]) : _hx[i + offset];
                    var hy = f == 0 ? .5 * (_hy[i] + _hy[i - _plane]) : _hy[i + offset];
                    port[j] = new(p.Ex + e * Value(_ex[i]), p.Ey + e * Value(_ey[i]),
                        p.Hx + h * Value(hx), p.Hy + h * Value(hy));
                }
        }

        // dft_flux::flux for the full monitor. Unlike order projection
        // this also includes the near field at a finite record length.
        private double PlaneFlux(bool front, NanoDirection ray, DftPlane incident)
        {
            var monitor = front ? _frontFlux : _backFlux;
            double ax = _omega * ray.X * _grid.Mesh.Dx, ay = _omega * ray.Y * _grid.Mesh.Dy;
            double flux = 0;
            for (int j = 0; j < _nx * _ny; j++)
            {
                var field = monitor.At(j);
                if (front)
                {
                    double angle = ax * (j % _nx) + ay * (j / _nx);
                    var x = Phase(angle + .5 * ax);
                    var y = Phase(angle + .5 * ay);
                    Fields Shift(Fields v) => new(v.Ex * x, v.Ey * y, v.Hx * y, v.Hy * x);
                    field -= new DftPlane(Shift(incident.First), Shift(incident.Second), incident.Fraction);
                }
                if (_parity != 0)
                {
                    // The tangential products are even under reflection.
                    // Count each edge once in the full period. Ex is at a
                    // half index, Ey at a vertex including both mirror planes.
                    int col = j % _nx;
                    double wx = col == _nx - 1 ? 0 : 2;
                    double wy = col == 0 || col == _nx - 1 ? 1 : 2;
                    Fields Weight(Fields v) => v with { Ex = wx * v.Ex, Ey = wy * v.Ey };
                    field = new(Weight(field.First), Weight(field.Second), field.Fraction);
                }
                flux += field.Flux;
            }
            return flux * (_grid.Mesh.Dx / 1000) * (_grid.Mesh.Dy / 1000);
        }

        private static double Norm2(DftPlane p) =>
            (1 - p.Fraction) * Norm2(p.First) + p.Fraction * Norm2(p.Second);

        private static double Norm2(Fields f)
        {
            static double Square(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;
            return Square(f.Ex) + Square(f.Ey) + Square(f.Hx) + Square(f.Hy);
        }

        internal static DiffractionPower[] Solve(NanoUnitCell cell, Grid grid, double nm, bool s, int[] checkpoints,
            Action<int>? progress, CancellationToken token, out NanoBlochWindow review,
            Action<NanoFieldSlice>? store = null, IProgress<NanoFieldSlice>? live = null)
        {
            var ray = cell.Scene.Incident;
            double azimuth = cell.Scene.IncidenceDegrees == 0 ? 0 : cell.Scene.AzimuthDegrees;
            var orders = new List<PortOrder>();
            foreach (var (m, n) in grid.Orders)
            {
                double x = ray.X + nm * m / cell.X, y = ray.Y + nm * n / cell.Y;
                if (m == 0 && n == 0) orders.Add(new(m, n, ray));
                else if (NanoDirection.Propagates(x * x + y * y))
                    orders.Add(new(m, n, new(x, y, Math.Sqrt(1 - x * x - y * y))));
            }
            token.ThrowIfCancellationRequested();
            // With a separate empty run, save its final DFT once and reuse
            // that reference for every sample checkpoint (save-minus-flux).
            int[] airSteps = grid.AirSteps > 0 ? [grid.AirSteps] : checkpoints;
            using var air = new BlochYee(cell, grid, nm, true, s, token)
                .Run(ray, s, azimuth, [new(0, 0, ray)], airSteps, null, token).GetEnumerator();
            var specimen = new BlochYee(cell, grid, nm, false, s, token, monitor: store != null);
            if (store != null)
                specimen._recorders = cell.Scene.Monitors.Select((m, index) => (m, index))
                    .Where(x => x.m.IsS == s && Math.Abs(x.m.WavelengthNm - nm) <= 1e-9)
                    .Select(x => (x.index, new FieldRecorder(cell, grid, x.m, nm, specimen._parity, specimen.Index,
                        specimen.Reader(x.m.Component), x.index == 0 ? live : null, specimen._dielectric!, token))).ToArray();
            using var data = specimen.Run(ray, s, azimuth, orders.ToArray(), checkpoints, progress, token).GetEnumerator();
            double area = grid.Nx * (grid.Mesh.Dx / 1000) * grid.Ny * (grid.Mesh.Dy / 1000);
            var output = new DiffractionPower[orders.Count];
            BlochPorts[]? last = null;
            BlochPorts incident = default;
            double initialT = 0, initialR = 0;
            int settled = 0;
            review = null!;
            foreach (int steps in checkpoints)
            {
                if (((last == null || grid.AirSteps == 0) && !air.MoveNext()) || !data.MoveNext()) throw new InvalidOperationException();
                BlochPorts source = air.Current[0];
                if (!(source.Front.Flux > 1e-15 && source.Back.Flux > 1e-15))
                    throw new ArithmeticException("FDTD 入射参考功率不足，请检查网格和监视面。");

                var change = new PowerChange();
                double fieldDelta = Norm2(source.Front - incident.Front) + Norm2(source.Back - incident.Back);
                double totalT = 0, totalR = 0;
                bool passive = true;
                for (int i = 0; i < orders.Count; i++)
                {
                    var o = orders[i];
                    var f = data.Current[i];
                    var reflected = o.M == 0 && o.N == 0 ? f.Front - source.Front : f.Front;
                    double t = f.Back.Flux / source.Back.Flux;
                    double r = -reflected.Flux / source.Front.Flux;
                    if (!double.IsFinite(t + r))
                        throw new ArithmeticException("FDTD 功率未收敛，请减小网格间距并检查监视面位置。");
                    if (last != null)
                    {
                        change.Add(t - output[i].Transmission, r - output[i].Reflection);
                        fieldDelta += Norm2(f.Front - last[i].Front) + Norm2(f.Back - last[i].Back);
                    }
                    passive &= Math.Min(t, r) >= -1e-10;
                    output[i] = new(o.M, o.N, t, r, o.Ray);
                    totalT += t;
                    totalR += r;
                }
                last = data.Current;
                incident = source;
                if (steps < grid.Mesh.Steps) continue;
                if (steps == grid.Mesh.Steps)
                {
                    initialT = totalT;
                    initialR = totalR;
                }
                // Compare complex phasors, not just their scalar norm: equal
                // powers on either side of an oscillation can mask a phase drift.
                double delta = Math.Sqrt(fieldDelta / (Norm2(source.Front) + Norm2(source.Back)));
                double mismatch = Math.Abs(source.Front.Flux / source.Back.Flux - 1);
                var issues = NanoTimeIssue.None;
                if (!passive) issues |= NanoTimeIssue.NegativePower;
                if (!(change.Maximum <= .01)) issues |= NanoTimeIssue.OrderDrift;
                if (!(delta <= .005)) issues |= NanoTimeIssue.FieldDrift;
                if (!(totalT + totalR <= 1.01)) issues |= NanoTimeIssue.ExcessPower;
                if (!(mismatch < .02)) issues |= NanoTimeIssue.IncidentMismatch;
                settled = issues == NanoTimeIssue.None ? settled + 1 : 0;
                if (steps != grid.Mesh.Steps && settled == 1) issues |= NanoTimeIssue.InsufficientWindows;
                bool stable = issues == NanoTimeIssue.None;
                review = new(steps, steps * grid.Dt / 299.792458, initialT, initialR, delta, change.Maximum, stable)
                {
                    Issues = issues, IncidentMismatch = mismatch,
                    MonitorT = specimen.PlaneFlux(false, ray, default) / (area * source.Back.Flux),
                    MonitorR = -specimen.PlaneFlux(true, ray, source.Front) / (area * source.Front.Flux)
                };
                if (stable) break;
            }
            if (specimen._recorders != null)
                foreach (var (index, recorder) in specimen._recorders) store!(recorder.Slice() with { MonitorIndex = index });
            return output;
        }
    }

    // SizeGrid bounds the initial record in both steps and cell updates.
    // Let either mesh run for up to six such records. A second fixed step
    // cap would shorten the allowed physical time when dt decreases.
    internal static int[] BlochCheckpoints(int steps, bool extend)
    {
        if (!extend) return [steps * 3 / 4, steps];
        var ends = new int[12];
        ends[0] = steps * 3 / 4;
        // Compute each half-record from the origin to avoid accumulating
        // half-step rounding errors when the initial step count is odd.
        for (int half = 2; half <= ends.Length; half++)
            ends[half - 1] = checked(half * steps) / 2;
        return ends;
    }

    internal static NanoSpectrumSample[] ScanBloch(NanoUnitCell cell, Grid fine, Grid? coarse, double[] wavelengths,
        IProgress<NanoProgress>? progress, CancellationToken token, IProgress<NanoFieldSlice>? live = null)
    {
        var captures = cell.Scene.Monitors.Select(m => (Index: Array.FindIndex(wavelengths,
            nm => Math.Abs(nm - m.WavelengthNm) <= 1e-9), m.IsS)).ToHashSet();
        if (captures.Any(c => c.Index < 0)) throw new InvalidDataException("场监视器波长须与仿真波段中的采样点一致。");
        var band = cell.Scene.BlochBand;
        var precision = cell.Scene.Precision;
        int count = wavelengths.Length;
        var samples = new NanoSpectrumSample[count];
        int done = 0;
        const int total = 1000000;
        double Work(Grid g) => (double)g.Nx * g.Ny * g.Nz * g.Mesh.Steps;
        double length = Work(fine) + (coarse == null ? 0 : Work(coarse));
        var reviews = coarse == null ? null : new NanoMeshReview[count];
        var fractions = new double[count];
        double completed = 0;
        // Each wavelength owns both polarizations and both mesh histories.
        // Only progress and the final ordered array cross worker boundaries.
        void RunPoint(int j)
        {
            token.ThrowIfCancellationRequested();
            double cursor = 0;
            double nm = wavelengths[j];
            void Report(double value, int pol, double time)
            {
                if (progress == null) return;
                lock (fractions)
                {
                    completed += value - fractions[j];
                    fractions[j] = value;
                    int next = Math.Min(total - 1, (int)completed);
                    if (next <= done) return;
                    done = next;
                    progress.Report(new(done, total) { Wavelength = nm, IsS = pol == 1, ElapsedFs = time });
                }
            }
            (NanoSpectrumSample Sample, DiffractionPower[][] Power) Compute(Grid grid)
            {
                double part = total * Work(grid) / (2 * count * length);
                var powers = new DiffractionPower[2][];
                var windows = new NanoBlochWindow[2];
                var fields = new List<NanoFieldSlice>();
                var checkpoints = BlochCheckpoints(grid.Mesh.Steps, precision != null || band?.AutoExtend == true);
                for (int pol = 0; pol < 2; pol++)
                {
                    token.ThrowIfCancellationRequested();
                    powers[pol] = BlochYee.Solve(cell, grid, nm, pol != 0, checkpoints,
                        progress == null ? null : step => Report(cursor + part * step / checkpoints[^1],
                            pol, step * grid.Dt / 299.792458), token, out windows[pol],
                        ReferenceEquals(grid, fine) && captures.Contains((j, pol == 1)) ? fields.Add : null, live);
                    cursor += part;
                    Report(cursor, pol, windows[pol].DurationFs);
                }
                var sample = Combine(cell.Scene, nm, powers, windows.All(w => w.Stable)) with
                {
                    Field = fields.Count == 0 ? null : NanoFieldSlice.Group(fields),
                    BlochReview = new(grid.Mesh.Steps, windows[0], windows[1])
                };
                return (sample, powers);
            }
            var current = Compute(fine);
            samples[j] = current.Sample;
            if (coarse == null) return;
            var previous = Compute(coarse);
            double Bound(int pol)
            {
                var change = new PowerChange();
                var left = previous.Power[pol].ToDictionary(o => (o.M, o.N));
                var right = current.Power[pol].ToDictionary(o => (o.M, o.N));
                foreach (var key in left.Keys.Union(right.Keys))
                {
                    var a = left.GetValueOrDefault(key);
                    var b = right.GetValueOrDefault(key);
                    change.Add(a.Transmission - b.Transmission, a.Reflection - b.Reflection);
                }
                return change.Maximum;
            }
            double p = Bound(0), s = Bound(1);
            reviews![j] = new(coarse.Mesh.Step, fine.Mesh.Step, previous.Sample, current.Sample, Math.Max(p, s), false)
            {
                PPowerChange = p,
                SPowerChange = s
            };
        }
        // Bound concurrent grids by both core count and working set. Include
        // padded rows, complex D/E/H, PML, pole histories and temporary tables.
        long Bytes(Grid g) => 640L * (g.Nx + 2) * (g.Ny + 2) * g.Nz;
        long budget = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 4;
        long peak = Bytes(fine) + (coarse == null ? 0 : Bytes(coarse));
        int workers = (int)Math.Clamp(budget / peak, 1, Math.Max(1, Environment.ProcessorCount / 2));
        if (band != null || precision != null || workers == 1)
        {
            for (int j = 0; j < count; j++) RunPoint(j);
        }
        else
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new(0, total));
            token.ThrowIfCancellationRequested();
            try
            {
                Parallel.For(0, count, new ParallelOptions
                {
                    MaxDegreeOfParallelism = workers,
                    CancellationToken = token
                }, RunPoint);
            }
            catch (AggregateException failures)
            {
                token.ThrowIfCancellationRequested();
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures.Flatten().InnerExceptions[0]).Throw();
                throw;
            }
        }
        token.ThrowIfCancellationRequested();
        if (fine.Orders.Count > 1)
            ReviewCutoffs(cell, fine, samples, token);
        if (reviews != null)
            for (int j = 0; j < count; j++)
            {
                var sample = samples[j];
                var check = reviews[j] with { NearCutoff = sample.Cutoff != null };
                samples[j] = sample with
                {
                    MeshReview = check,
                    Resolved = check.Consistent
                };
            }
        progress?.Report(new(total, total));
        return samples;
    }
}
