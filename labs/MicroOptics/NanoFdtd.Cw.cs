// Direct translation of NanoComp/meep v1.25.0 src/cw_fields.cpp and
// src/bicgstab.cpp. Copyright (C) 2005-2022 Massachusetts Institute of
// Technology. GPL-2.0-or-later. See third_party/meep/README.md.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

// A user-specified, nondispersive epsilon for all solid regions, vacuum outside.
// update_eh.cpp explicitly excludes dispersive media during solve_cw.
public sealed record NanoContinuousWave(double Permittivity, double Tolerance = 1e-8,
    int MaximumIterations = 1000, int L = 2)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoEigenSearch? EigenSearch { get; init; }
    internal void Validate(NanoScene scene)
    {
        var d = scene.Finite!;
        if (EigenSearch is { } q && (!(q.Tolerance > 0 && q.Tolerance < 1) ||
            q.MaximumSteps is < 1 or > 10000 || d.VerifyMesh))
            throw new InvalidDataException("请检查本征频率容差与迭代次数，并关闭双网格。");
        if (!(Permittivity >= 1 && double.IsFinite(Permittivity) && Tolerance is > 0 and < 1) ||
            MaximumIterations is < 1 or > 100000 || L is < 1 or > 32)
            throw new InvalidDataException("请检查连续波介电常数、相对残差、迭代上限和 L。");
        if (scene.SubpixelInterfaces || d.Nonlinearity != null || d.Radiation != null ||
            scene.Monitors.Any(m => m.Probe != null || m.WavelengthNm != scene.Wavelength) ||
            d.Sources(scene).Any(s => s.WavelengthNm != scene.Wavelength || s.Profile?.EndFs == null))
            throw new InvalidDataException("稳态求解需同波长连续源和截面。请关闭亚网格、非线性、积分面和时域探针。");
    }
}

public sealed record NanoEigenSearch(double Tolerance = 1e-7, int MaximumSteps = 100);
public sealed record NanoEigenEstimate(Complex Frequency, int Steps, double LastChange, bool Converged);

public sealed record NanoCwConvergence(int Iterations, double RelativeResidual)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoEigenEstimate? Eigen { get; init; }
}

internal sealed partial class NanoFdtd
{
    private sealed partial class FiniteYee
    {
        private readonly double[][]? _cwInverse;
        private readonly record struct CwEdge(int Component, int Index, bool U, bool W);
        private CwEdge[]? _eigenEdges;
        private readonly record struct MetalU(int Component, int Index, int NeighborA, int NeighborB, NanoMeepPml Layer);
        private MetalU[]? _metalU;

        // step_db.cpp updates U on owned metallic faces before zero_metal
        // clears the physical D component. U remains in fields_to_array.
        private void AdvanceMetalU()
        {
            double scale = _grid.Dt/_grid.Mesh.Step;
            foreach (ref readonly var face in _metalU!.AsSpan())
            {
                int c = face.Component, i = face.Index;
                int a = (c+1)%3, b = (c+2)%3;
                double curl = _field[b+3][i] - (face.NeighborA < 0 ? 0 : _field[b+3][face.NeighborA]) +
                    (face.NeighborB < 0 ? 0 : _field[a+3][face.NeighborB]) - _field[a+3][i];
                var p = face.Layer;
                _u[c][i] = ((p.Kappa-p.Sigma)*_u[c][i]+scale*curl)*(1/(p.Kappa+p.Sigma));
            }
        }

        // structure.cpp::use_pml partitions each axis into two absorber
        // chunks and an interior chunk. Only allocated auxiliary components
        // enter fields_to_array and the Rayleigh quotient.
        private CwEdge[] EigenEdges(NanoFinitePlan plan)
        {
            int pad = (int)(plan.Mesh.PmlThicknessNm/plan.Mesh.Step + 1.5);
            int[] extent = [plan.Nx,plan.Ny,plan.Nz];
            var edges = new List<CwEdge>();
            var metal = new List<MetalU>();
            for (int c = 0; c < 6; c++)
            {
                int axis = c%3;
                int x0 = (axis == 0) == (c >= 3) ? 1 : 0;
                int y0 = (axis == 1) == (c >= 3) ? 1 : 0;
                int z0 = (axis == 2) == (c >= 3) ? 1 : 0;
                for (int x = x0; x < plan.Nx+x0; x++)
                for (int y = y0; y < plan.Ny+y0; y++)
                for (int z = plan.Nz-1; z >= 0; z--)
                {
                    bool InPml(int d)
                    {
                        int i = d == 0 ? x-x0 : d == 1 ? y-y0 : z;
                        return i < pad || i >= extent[d]-pad;
                    }
                    int a = (axis+1)%3, b = (axis+2)%3;
                    int index = Index(x,y,z);
                    edges.Add(new(c,index,InPml(b),InPml(axis)));
                    if (c < 3 && InPml(b) && (x == plan.Nx || y == plan.Ny || z < z0))
                    {
                        int pos = a == 0 ? x : a == 1 ? y : z;
                        metal.Add(new(c,index,a == 2 && z == 0 ? -1 : index-Stride(a),
                            b == 2 && z == 0 ? -1 : index-Stride(b),_pml[a][pos == extent[a] ? 0 : pos]));
                    }
                }
            }
            _metalU = metal.ToArray();
            return edges.ToArray();
        }

        private void CopyEigen(double[] v, int part, bool toField)
        {
            int j = part;
            foreach (ref readonly var edge in _eigenEdges!.AsSpan())
            {
                int c = edge.Component, i = edge.Index;
                if (toField)
                {
                    double flux = _flux[c][i] = v[j];
                    j += 2;
                    // With no auxiliary U, step_curl updates the D/B
                    // accumulator in place, including a transverse PML.
                    _u[c][i] = edge.U ? v[j] : flux;
                    if (edge.U) j += 2;
                    if (edge.W)
                    {
                        _w[c][i] = v[j];
                        _field[c][i] = v[j+2];
                        j += 4;
                    }
                    else _w[c][i] = _field[c][i] = c >= 3 ? flux : flux*_cwInverse![c][i];
                }
                else
                {
                    v[j] = _flux[c][i];
                    j += 2;
                    if (edge.U) { v[j] = _u[c][i]; j += 2; }
                    if (edge.W)
                    {
                        v[j] = _w[c][i];
                        v[j+2] = _field[c][i];
                        j += 4;
                    }
                }
            }
        }

        // cw_fields.cpp::fields_to_array, array_to_fields. All six faces
        // have PML, so all components have U, W and a separate E or H.
        // Keep the real and imaginary entries interleaved for bicgstabL.
        private void CopyCw(double[] vector, int part, bool toField)
        {
            if (_eigenEdges != null) { CopyEigen(vector,part,toField); return; }
            int j = part;
            for (int c = 0; c < 6; c++)
            {
                Copy(_flux[c]);
                Copy(_u[c]);
                Copy(_w[c]);
                Copy(_field[c]);
            }

            void Copy(double[] v)
            {
                for (int k = 0; k < _grid.Nz - 1; k++)
                for (int y = 0; y < _grid.Ny; y++)
                for (int i = Index(0, y, k), end = i + _grid.Nx; i < end; i++, j += 2)
                {
                    if (toField) v[i] = vector[j];
                    else vector[j] = v[i];
                }
            }
        }

        private NanoFieldSlice SolveCw(NanoScene scene, NanoFinitePlan plan, NanoContinuousWave settings,
            NanoExcitation[]? sources, IProgress<NanoProgress>? progress, CancellationToken token,
            FieldGrid[] planes, int offset, int total)
        {
            var imaginary = new FiniteYee(scene, plan, token, _threads);
            FiniteYee[] pair = [this, imaginary];
            if (settings.EigenSearch != null)
            {
                _eigenEdges = imaginary._eigenEdges = EigenEdges(plan);
                imaginary._metalU = _metalU;
            }
            var x = new double[_eigenEdges?.Sum(edge => 2+(edge.U ? 2 : 0)+(edge.W ? 4 : 0)) ??
                48 * plan.Nx * plan.Ny * plan.Nz];
            var b = new double[x.Length];
            double dt = _grid.Dt / 1000, inv = 1 / dt;
            var iomega = (Complex.One - Complex.FromPolarCoordinates(1, -2 * Math.PI * (1000 / scene.Wavelength) * dt)) * inv;
            // The initial source-free allocation step gives zero fields and t=dt.
            // As in step_source(...,true), take the difference of dipoles.
            foreach (int group in new[] { 3, 0 })
            {
                double t = dt + (group == 3 ? 0 : .5 * dt);
                foreach (var src in group == 3 ? _magnetic : _electric)
                {
                    Complex current = (src.Pulse.Dipole(t + dt) - src.Pulse.Dipole(t)) / dt;
                    double scale = Math.Pow(1000 / _grid.Mesh.Step, src.EmptyAxes);
                    foreach (var tap in src.Taps)
                    {
                        var a = -dt * (current * (scale * tap.Weight));
                        _flux[src.Axis][tap.Index] += a.Real;
                        imaginary._flux[src.Axis][tap.Index] += a.Imaginary;
                    }
                }
                foreach (var f in pair) f.UpdateFields(group);
            }
            for (int p = 0; p < 2; p++) pair[p].CopyCw(b, p, false);
            if (b.All(v => v == 0)) throw new InvalidDataException("连续波源电流为零。");
            for (int i = 0; i < b.Length; i++) b[i] *= -inv;

            void Step(double[] v, double[]? output)
            {
                token.ThrowIfCancellationRequested();
                for (int p = 0; p < 2; p++)
                {
                    var f = pair[p];
                    f.CopyCw(v, p, true);
                    f.Advance(3);
                    f.UpdateFields(3);
                    if (f._metalU != null) f.AdvanceMetalU();
                    f.Advance(0);
                    f.UpdateFields(0);
                    if (output != null) f.CopyCw(output, p, false);
                }
            }
            void FieldOp(double[] v, double[] y)
            {
                Step(v, y);
                for (int i = 0; i < v.Length; i += 2)
                {
                    var term = iomega * new Complex(v[i], v[i + 1]);
                    y[i] = (y[i] - v[i]) * inv + term.Real;
                    y[i + 1] = (y[i + 1] - v[i + 1]) * inv + term.Imaginary;
                }
            }
            var convergence = BicgstabL(settings, x, FieldOp, b,
                iteration => progress?.Report(new(offset + iteration, total)));
            // cw_fields.cpp::estimate_eigfreq. The matvec overwrites x.
            // Keep b normalized for the next solve and for the final field.
            Complex Estimate()
            {
                x.CopyTo(b,0);
                FieldOp(b,x);
                Complex dot = default;
                double norm2 = 0;
                for (int i = 0; i < b.Length; i += 2)
                {
                    var bi = new Complex(b[i],b[i+1]);
                    norm2 += bi.Real*bi.Real + bi.Imaginary*bi.Imaginary;
                    dot += Complex.Conjugate(bi)*new Complex(x[i],x[i+1]);
                }
                double scale = 1/Math.Sqrt(norm2);
                for (int i = 0; i < b.Length; i++) b[i] *= scale;
                var frequency = Complex.Log(1-(iomega-dot/norm2)*dt)/new Complex(0,-2*Math.PI*dt);
                if (!Complex.IsFinite(frequency)) throw new ArithmeticException("本征频率出现非有限值。");
                return frequency;
            }
            if (settings.EigenSearch is { } search)
            {
                var frequency = Estimate();
                for (int iter = 1; iter <= search.MaximumSteps; iter++)
                {
                    convergence = BicgstabL(settings,x,FieldOp,b,_ => token.ThrowIfCancellationRequested());
                    var next = Estimate();
                    double delta = (next-frequency).Magnitude;
                    frequency = next;
                    bool done = delta <= search.Tolerance*next.Magnitude;
                    convergence = convergence with { Eigen = new(next,iter,delta,done) };
                    if (done) break;
                }
                b.CopyTo(x,0);
            }
            Step(x, null);
            // solve_cw returns the fields after a final source-free step.
            // Read complex fields directly, without a time-domain DFT.
            var result = NanoFieldSlice.Group(scene.Monitors.Select((m, i) =>
            {
                int c = (int)m.Component;
                var recorder = new FieldRecorder(_grid, m, m.WavelengthNm, 0, Index,
                    j => new Complex(_field[c][j], imaginary._field[c][j]), null, _dielectric,
                    token, planes[i], default, scene.Finite!.Dipole.Axis, scene.Finite.Source);
                return recorder.Slice(false) with { MonitorIndex = i, Excitations = sources,
                    IsFrequencyDomain = true, Step = convergence.Iterations, TimeFs = 0, ContinuousWave = convergence };
            }));
            progress?.Report(new(offset + settings.MaximumIterations, total));
            return result;
        }
    }

    // bicgstab.cpp, single-process sum_to_all and max_to_all. C# double
    // accumulators replace C++ long double for the scaled norm.
    private static NanoCwConvergence BicgstabL(NanoContinuousWave settings, double[] x,
        Action<double[], double[]> op, double[] b, Action<int> report)
    {
        static double Dot(double[] x, double[] y)
        {
            double sum = 0;
            for (int i = 0; i < x.Length; i++) sum += x[i] * y[i];
            return sum;
        }
        static double Norm(double[] x)
        {
            double max = 0, sum = 0;
            foreach (var v in x) max = Math.Max(max, Math.Abs(v));
            if (max == 0) return 0;
            double scale = 1 / max;
            foreach (var v in x)
            {
                double a = v * scale;
                sum += a * a;
            }
            return max * Math.Sqrt(sum);
        }
        static void Xpay(double[] x, double a, double[] y)
        {
            for (int i = 0; i < x.Length; i++) x[i] += a * y[i];
        }

        int n = x.Length, l = settings.L;
        double[][] Work() => Enumerable.Range(0, l + 1).Select(_ => new double[n]).ToArray();
        var r = Work();
        var u = Work();
        double bnrm = Norm(b);
        if (bnrm == 0) bnrm = 1;
        int iteration = 0;
        var gamma = new double[l + 1];
        var gp = new double[l + 1];
        var gpp = new double[l + 1];
        var tau = new double[l * l];
        var sigma = new double[l + 1];
        var rtilde = new double[n];
        op(x, r[0]);
        for (int m = 0; m < n; m++) rtilde[m] = r[0][m] = b[m] - r[0][m];
        double scale = 1 / Norm(rtilde);
        for (int m = 0; m < n; m++) rtilde[m] *= scale;
        double rho = 1, alpha = 0, omega = 1, residual;
        const string failure = "BiCGSTAB(L) 未收敛，请检查连续波设置。";
        while ((residual = Norm(r[0])) > settings.Tolerance * bnrm)
        {
            report(++iteration);
            rho = -omega * rho;
            for (int j = 0; j < l; j++)
            {
                if (Math.Abs(rho) < 1e-30) throw new ArithmeticException(failure);
                double rho1 = Dot(r[j], rtilde);
                double beta = alpha * rho1 / rho;
                rho = rho1;
                for (int i = 0; i <= j; i++)
                for (int m = 0; m < n; m++) u[i][m] = r[i][m] - beta * u[i][m];
                op(u[j], u[j + 1]);
                alpha = rho / Dot(u[j + 1], rtilde);
                for (int i = 0; i <= j; i++) Xpay(r[i], -alpha, u[i + 1]);
                op(r[j], r[j + 1]);
                Xpay(x, alpha, u[0]);
            }
            for (int j = 1; j <= l; j++)
            {
                for (int i = 1; i < j; i++)
                {
                    int ij = (j - 1) * l + i - 1;
                    tau[ij] = Dot(r[j], r[i]) / sigma[i];
                    Xpay(r[j], -tau[ij], r[i]);
                }
                sigma[j] = Dot(r[j], r[j]);
                gp[j] = Dot(r[0], r[j]) / sigma[j];
            }
            omega = gamma[l] = gp[l];
            for (int j = l - 1; j >= 1; j--)
            {
                gamma[j] = gp[j];
                for (int i = j + 1; i <= l; i++) gamma[j] -= tau[(i - 1) * l + j - 1] * gamma[i];
            }
            for (int j = 1; j < l; j++)
            {
                gpp[j] = gamma[j + 1];
                for (int i = j + 1; i < l; i++) gpp[j] += tau[(i - 1) * l + j - 1] * gamma[i + 1];
            }
            Xpay(x, gamma[1], r[0]);
            Xpay(r[0], -gp[l], r[l]);
            Xpay(u[0], -gamma[l], u[l]);
            for (int j = 1; j < l; j++)
            {
                Xpay(x, gpp[j], r[j]);
                Xpay(r[0], -gp[j], r[j]);
                Xpay(u[0], -gamma[j], u[j]);
            }
            if (iteration == settings.MaximumIterations) throw new ArithmeticException(failure);
        }
        if (!double.IsFinite(residual / bnrm)) throw new ArithmeticException(failure);
        return new(iteration, residual / bnrm);
    }
}
