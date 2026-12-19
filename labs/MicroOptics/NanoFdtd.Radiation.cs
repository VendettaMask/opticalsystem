using System.Numerics;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // A Rayleigh threshold is a branch point, not a damped pole. A finite
    // pulse and an absorbing layer cannot resolve its limiting admittance.
    // For in-plane ridges the two scalar Yee systems decouple. Check their
    // time-harmonic limit with outgoing air half-spaces and no PML. The
    // transverse mesh is in real space; the DFT is only an air port map.
    internal sealed class RadiationCheck
    {
        private readonly NanoUnitCell _cell;
        private readonly int _n, _nz;
        private readonly double _pitch, _dx, _dz, _top, _slope;
        private readonly bool _alongY;
        private readonly Complex[] _phase;

        // Bound both memory per solve and total work per scan. Refuse a
        // check that cannot represent every propagating lateral channel.
        internal static bool FitsBudget(NanoUnitCell cell, double spacing, int count)
        {
            double pitch = cell.UniformX ? cell.Y : cell.X;
            double n = Math.Max(4, Math.Ceiling(pitch / spacing));
            double nz = Math.Ceiling((cell.Interfaces[0] - cell.Interfaces[^1]) / spacing);
            return n <= 128 && nz <= 256 && n > 4 * pitch / FirstNm &&
                n * n * n * (nz + 3) * count <= 2e9;
        }

        internal double Spacing => Math.Max(_dx, _dz);

        internal RadiationCheck(NanoUnitCell cell, double step)
        {
            _cell = cell;
            _alongY = cell.UniformX;
            _pitch = _alongY ? cell.Y : cell.X;
            _slope = _alongY ? cell.Scene.Incident.Y : cell.Scene.Incident.X;
            _top = cell.Interfaces[0];
            double depth = _top - cell.Interfaces[^1];
            _n = Math.Max(4, (int)Math.Ceiling(_pitch / step));
            _nz = (int)Math.Ceiling(depth / step);
            _dx = _pitch / _n;
            _dz = depth / _nz;
            _phase = Enumerable.Range(0, _n).Select(j => Complex.FromPolarCoordinates(1, 2 * Math.PI * j / _n)).ToArray();
        }

        internal (NanoDiffractionOrder[] P, NanoDiffractionOrder[] S) Evaluate(int nm, CancellationToken token) =>
            (Solve(nm, true, token), Solve(nm, false, token));

        private NanoDiffractionOrder[] Solve(int nm, bool tm, CancellationToken token)
        {
            int n = _n;
            double k = 2 * Math.PI / nm;
            var material = Fits.Select(poles => poles.Aggregate(Complex.One, (epsilon, pole) =>
            {
                double u = pole.Resonance / nm;
                return epsilon + pole.Strength / new Complex(1 - u * u, -pole.Damping * u);
            })).ToArray();
            var transverse = Complex.FromPolarCoordinates(1, k * _slope * _dx);
            double ratio = _dz * _dz / (_dx * _dx), h2 = k * k * _dz * _dz;
            var advance = new Complex[n];
            var flux = new double[n];
            for (int j = 0; j < n; j++)
            {
                int m = j <= n / 2 ? j : j - n;
                double x = _slope + m * nm / _pitch;
                double q = 1 - x * x;
                if (Math.Abs(q) <= NanoDirection.GrazingTolerance) q = 0;
                // Outgoing root of r + 1/r = 2 - (kz dz)^2. Use the exact
                // transverse momentum, including the double root r=1.
                double b = 1 - .5 * h2 * q;
                if (q > 0)
                {
                    flux[j] = Math.Sqrt(h2 * q * (1 - .25 * h2 * q));
                    advance[j] = new(b, flux[j]);
                }
                else advance[j] = 1 / (b + Math.Sqrt((b - 1) * (b + 1)));
            }
            var kernel = new Complex[n];
            for (int j = 0; j < n; j++)
                for (int m = 0; m < n; m++) kernel[j] += _phase[j * m % n] * advance[m] / n;
            var air = new RcwaMatrix(n);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++) air[i, j] = kernel[(n + i - j) % n];

            // Tangential E is continuous. The dual area of each Yee edge
            // averages epsilon, including both cells at a material boundary.
            // Keep an air sample beyond each face. For TM the first normal
            // difference straddles the material jump; the radiation map
            // must act on a pure-air edge, never on that interface.
            var rows = new Complex[_nz + 4][];
            for (int z = -2; z <= _nz + 1; z++)
            {
                token.ThrowIfCancellationRequested();
                var row = rows[z + 2] = new Complex[n];
                for (int j = 0; j < n; j++)
                {
                    double x = (j + .5) * _dx - .5 * _pitch;
                    var medium = _cell.MaterialAt(_alongY ? 0 : x, _alongY ? x : 0, _top - (z + .5) * _dz);
                    row[j] = medium.HasValue ? material[(int)medium] : Complex.One;
                }
            }
            // Eliminate z slices starting at the transmitted half-space.
            // U is the parallel H at cell centres for TM, parallel E at
            // corners for TE. Store only bounded forward propagation maps.
            var maps = new RcwaMatrix[_nz + (tm ? 2 : 3)];
            var next = air;
            for (int z = maps.Length - 1; z >= 0; z--)
            {
                token.ThrowIfCancellationRequested();
                var up = rows[z];
                var middle = rows[z + 1];
                var lhs = new RcwaMatrix(n);
                var rhs = new RcwaMatrix(n);
                for (int i = 0; i < n; i++)
                {
                    int l = (i + n - 1) % n, r = (i + 1) % n;
                    Complex top = tm ? 2 / (up[i] + middle[i]) : 1;
                    Complex bottom = tm ? 2 / (middle[i] + rows[z + 2][i]) : 1;
                    Complex left = tm ? 2 / (middle[l] + middle[i]) : 1;
                    Complex right = tm ? 2 / (middle[i] + middle[r]) : 1;
                    Complex mass = tm ? 1 : .25 * (up[l] + up[i] + middle[l] + middle[i]);
                    for (int j = 0; j < n; j++) lhs[i, j] = -bottom * next[i, j];
                    lhs[i, i] += top + bottom + ratio * (left + right) - h2 * mass;
                    lhs[i, l] -= ratio * left * Complex.Conjugate(transverse);
                    lhs[i, r] -= ratio * right * transverse;
                    rhs[i, i] = top;
                }
                maps[z] = next = lhs.Solve(rhs);
            }

            // U(-1) = D U(0) + (I - D²) U_inc, D is the outgoing air map.
            var source = new RcwaMatrix(n);
            for (int j = 0; j < n; j++) source[j, 0] = 1 - advance[0] * advance[0];
            var front = (RcwaMatrix.Identity(n) - air * next).Solve(source);
            var u = new Complex[n];
            var v = new Complex[n];
            for (int i = 0; i < n; i++) u[i] = front[i, 0];
            foreach (var map in maps)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < n; i++)
                {
                    Complex sum = 0;
                    for (int j = 0; j < n; j++) sum += map[i, j] * u[j];
                    v[i] = sum;
                }
                (u, v) = (v, u);
            }

            var orders = new List<NanoDiffractionOrder>();
            for (int m = 0; m < n; m++)
            {
                if (flux[m] == 0) continue;
                Complex a = 0, b = 0;
                for (int j = 0; j < n; j++)
                {
                    var ph = Complex.Conjugate(_phase[j * m % n]);
                    a += ph * u[j];
                    b += ph * (front[j, 0] - 1);
                }
                double scale = flux[m] / (flux[0] * n * n);
                int index = m <= n / 2 ? m : m - n;
                double x = _slope + index * nm / _pitch;
                var direction = new NanoDirection(_alongY ? 0 : x, _alongY ? x : 0, Math.Sqrt(1 - x * x));
                orders.Add(new(_alongY ? 0 : index, _alongY ? index : 0, direction,
                    scale * a.Magnitude * a.Magnitude, scale * b.Magnitude * b.Magnitude, false, false));
            }
            return orders.OrderBy(o => o.M).ThenBy(o => o.N).ToArray();
        }
    }
}
