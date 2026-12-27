using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    private sealed partial class BlochYee
    {
        private readonly record struct PortOrder(int M, int N, NanoDirection Ray);

        private IEnumerable<Ports[]> Run(NanoDirection ray, bool s, double azimuth, PortOrder[] orders, int[] checkpoints,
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
            // Gaussian dipole. End the pulse well before the first readout.
            double dt = _grid.Dt, width = Math.Min(3200, _grid.Mesh.Steps * dt / 24);
            Complex Dipole(double t)
            {
                double delta = t - 6 * width;
                return Math.Abs(delta) > 6 * width ? 0 :
                    Math.Exp(-.5 * Math.Pow(delta / width, 2)) * Phase(-_timeOmega * delta);
            }

            var front = new Fields[size];
            var back = new Fields[size];
            var offset = Phase(-.5 * _timeOmega * dt);
            // Advance along k + time. H[k] needs old E[k..k+1], D[k]
            // needs new H[k-1..k]. Process smaller times first on a diagonal
            // so that no neighbour is overwritten before its last read.
            const int tile = 6;
            var phases = new Complex[tile];
            var currents = new Complex[tile];
            int check = 0, nextProgress = 0;
            for (int first = 0; first < checkpoints[^1];)
            {
                token.ThrowIfCancellationRequested();
                if (first >= nextProgress)
                {
                    progress?.Invoke(first);
                    nextProgress = first + 32;
                }
                int length = Math.Min(tile, checkpoints[check] - first);
                for (int t = 0; t < length; t++)
                {
                    double time = (first + t) * dt;
                    phases[t] = Phase(_timeOmega * ((first + t + 1) * dt));
                    currents[t] = time <= 12 * width ? Dipole((first + t + 1) * dt) - Dipole(time) : 0;
                }
                int planes = _grid.Nz - 1;
                for (int diagonal = 0; diagonal < planes + length - 1; diagonal++)
                    for (int t = Math.Max(0, diagonal - planes + 1); t <= Math.Min(diagonal, length - 1); t++)
                    {
                        int k = diagonal - t;
                        Curl(k, true);
                        if (k == 0) continue;
                        AdvanceD(k);
                        if (k == _grid.Source && currents[t] != Complex.Zero)
                            for (int j = 0; j < size; j++)
                            {
                                int i = Index(j % _nx, j / _nx, k);
                                _ex[i] += Pair(currents[t] * sourceX[j]);
                                _ey[i] += Pair(currents[t] * sourceY[j]);
                            }
                        if (!Vacuum(k)) Electric(k);
                        // Meep updates DFTs at E(t) and H(t - dt/2).
                        if (k == _grid.Front || k == _grid.Back)
                            Accumulate(k, k == _grid.Front ? front : back, phases[t], phases[t] * offset * .5);
                    }
                first += length;
                if (first == checkpoints[check])
                {
                    check++;
                    yield return Project();
                }
            }

            Ports[] Project()
            {
                return orders.Select(o =>
                {
                    token.ThrowIfCancellationRequested();
                    double x = _omega * o.Ray.X * _grid.Mesh.Dx, y = _omega * o.Ray.Y * _grid.Mesh.Dy;
                    // Centre Ex,Hy along Y and Ey,Hx along X. The half-edge
                    // offsets are part of the transform, not of the order index.
                    int area = _periodX * _ny;
                    var a = Math.Cos(y / 2) * Phase(-x / 2) / area;
                    var b = Math.Cos(x / 2) * Phase(-y / 2) / area;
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
                    return new Ports(Field(front), Field(back));
                }).ToArray();
            }
        }

        private void Accumulate(int k, Fields[] port, Complex e, Complex h)
        {
            int j = 0;
            for (int y = 0; y < _ny; y++)
                for (int i = Index(0, y, k), end = i + _nx; i < end; i++, j++)
                {
                    var p = port[j];
                    port[j] = new(p.Ex + e * Value(_ex[i]), p.Ey + e * Value(_ey[i]),
                        p.Hx + h * Value(_hx[i] + _hx[i - _plane]), p.Hy + h * Value(_hy[i] + _hy[i - _plane]));
                }
        }

        private static double Norm2(Fields f)
        {
            static double Square(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;
            return Square(f.Ex) + Square(f.Ey) + Square(f.Hx) + Square(f.Hy);
        }

        internal static DiffractionPower[] Solve(NanoUnitCell cell, Grid grid, double nm, bool s, int[] checkpoints,
            Action<int>? progress, CancellationToken token, out NanoBlochWindow review)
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
            using var air = new BlochYee(cell, grid, nm, true, s, token)
                .Run(ray, s, azimuth, [new(0, 0, ray)], checkpoints, null, token).GetEnumerator();
            using var data = new BlochYee(cell, grid, nm, false, s, token)
                .Run(ray, s, azimuth, orders.ToArray(), checkpoints, progress, token).GetEnumerator();
            var output = new DiffractionPower[orders.Count];
            Ports[]? last = null;
            Ports incident = default;
            double initialT = 0, initialR = 0;
            int settled = 0;
            review = null!;
            foreach (int steps in checkpoints)
            {
                if (!air.MoveNext() || !data.MoveNext()) throw new InvalidOperationException();
                Ports source = air.Current[0];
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
                bool good = passive && change.Maximum <= .01 && delta <= .005 && totalT + totalR <= 1.01 &&
                    Math.Abs(source.Front.Flux / source.Back.Flux - 1) < .02;
                settled = good ? settled + 1 : 0;
                bool stable = good && (steps == grid.Mesh.Steps || settled >= 2);
                review = new(steps, steps * grid.Dt / 299.792458, initialT, initialR, delta, change.Maximum, stable);
                if (stable) break;
            }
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

    private static NanoSpectrumSample[] ScanBloch(NanoUnitCell cell, Grid fine, Grid? coarse,
        IProgress<NanoProgress>? progress, CancellationToken token)
    {
        var band = cell.Scene.BlochBand;
        var precision = cell.Scene.Precision;
        int count = precision?.Count ?? (band!.LastNm - band.FirstNm + 1);
        var samples = new NanoSpectrumSample[count];
        int done = 0;
        const int total = 1000000;
        double Work(Grid g) => (double)g.Nx * g.Ny * g.Nz * g.Mesh.Steps;
        double length = Work(fine) + (coarse == null ? 0 : Work(coarse));
        var reviews = coarse == null ? null : new NanoMeshReview[count];
        double cursor = 0;
        for (int j = 0; j < count; j++)
        {
            double nm = precision?.At(j) ?? band!.FirstNm + j;
            (NanoSpectrumSample Sample, DiffractionPower[][] Power) Compute(Grid grid)
            {
                double part = total * Work(grid) / (2 * count * length);
                var powers = new DiffractionPower[2][];
                var windows = new NanoBlochWindow[2];
                var checkpoints = BlochCheckpoints(grid.Mesh.Steps, precision != null || band!.AutoExtend);
                for (int pol = 0; pol < 2; pol++)
                {
                    token.ThrowIfCancellationRequested();
                    powers[pol] = BlochYee.Solve(cell, grid, nm, pol != 0, checkpoints, step =>
                    {
                        int value = (int)(cursor + part * step / checkpoints[^1]);
                        if (value <= done) return;
                        done = value;
                        progress?.Report(new(done, total)
                        {
                            Wavelength = nm,
                            IsS = pol == 1,
                            ElapsedFs = step * grid.Dt / 299.792458
                        });
                    }, token, out windows[pol]);
                    cursor += part;
                }
                var sample = Combine(cell.Scene, nm, powers, windows.All(w => w.Stable)) with
                {
                    BlochReview = new(grid.Mesh.Steps, windows[0], windows[1])
                };
                return (sample, powers);
            }
            var current = Compute(fine);
            samples[j] = current.Sample;
            if (coarse == null) continue;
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
        token.ThrowIfCancellationRequested();
        if (fine.Orders.Count > 1 && (precision != null || cell.Scene.IncidenceDegrees != 0 || (!cell.UniformX && !cell.UniformY)))
            ReviewCutoffs(cell, fine, samples, token);
        if (reviews != null)
            for (int j = 0; j < count; j++)
            {
                var sample = samples[j];
                var check = reviews[j] with { NearCutoff = sample.Cutoff != null };
                samples[j] = sample with
                {
                    MeshReview = check,
                    Resolved = check.NearCutoff ? sample.Resolved : check.Consistent
                };
            }
        progress?.Report(new(total, total));
        return samples;
    }
}
