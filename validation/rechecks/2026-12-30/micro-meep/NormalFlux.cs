// NanoComp/meep v1.25.0, Copyright (C) 2005-2022 MIT.
// SPDX-License-Identifier: GPL-2.0-or-later
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

internal sealed partial class NanoFdtd
{
    // Record the seven archived frequencies across the whole monitor.
    // This runs on exactly the same fields as the broadband order trace.
    internal static void CompareNormalFlux(NanoScene scene, string[][] rows)
    {
        var cell = new NanoUnitCell(scene);
        var grid = Plan(cell);
        var waves = rows.Select(r => int.Parse(r[2])).ToArray();
        DftPlane[][][] Integrate(bool air)
        {
            var fdtd = new NanoFdtd(cell, grid, air, default);
            int area = fdtd._plane;
            var ports = new[] { fdtd._traces[0].Front, fdtd._traces[0].Back };
            var values = ports.Select(_ => waves.Select(_ => new DftPlane[area]).ToArray()).ToArray();
            var phase = waves.Select(nm => 2 * Math.PI * grid.Dt / nm).ToArray();
            double scale = grid.Dt / 1000 / Math.Sqrt(2 * Math.PI);
            fdtd.Propagate(false, null, default, step =>
            {
                for (int w = 0; w < waves.Length; w++)
                {
                    Complex e = Complex.FromPolarCoordinates(scale, phase[w] * step);
                    Complex h = Complex.FromPolarCoordinates(scale, phase[w] * (step - .5));
                    for (int m = 0; m < 2; m++)
                    {
                        var dest = values[m][w];
                        var plane = ports[m];
                        double f = plane.Fraction;
                        Fields Add(int i, bool first, Fields prev)
                        {
                            int di = MagneticNeighbour(f, first, area);
                            double H(double[] field) => f == 0 ? field[first ? i : i - area] : field[i + di];
                            return new(prev.Ex + e * fdtd._ex[i], prev.Ey + e * fdtd._ey[i],
                                prev.Hx + h * H(fdtd._hx), prev.Hy + h * H(fdtd._hy));
                        }
                        for (int j = 0; j < area; j++)
                        {
                            int i = plane.Plane * area + j;
                            var old = dest[j];
                            dest[j] = new(Add(i, true, old.First),
                                Add(f == 0 ? i : i + area, false, old.Second), f == 0 ? .5 : f);
                        }
                    }
                }
            });
            return values;
        }

        // vec.cpp::set_strides, loop_in_chunks.cpp::compute_boundary_weights
        // and dft.cpp::dft_flux::flux for this single-chunk, zero-k cell.
        // z=.53 is an E vertex: there is one E and two H entries per lateral
        // site, and the original uncentered loop uses E's flat index for H.
        // Retain the safe paired-plane value separately to quantify the effect.
        double NativeFront(DftPlane[] data, DftPlane air)
        {
            if (grid.FrontFraction != 0 || grid.Nx % 2 != 0 || grid.Ny % 2 != 0)
                throw new InvalidOperationException("Expected even periods and a vertex monitor.");
            static (int First, int Length)[] Chunks(int n, bool half) =>
                half ? [(-1, 1), (0, n), (n, 1)] : [(0, 1), (1, n)];
            static double Weight(int i, int n, bool half) => half
                ? i < 0 || i == n ? .125 : i == 0 || i == n - 1 ? .875 : 1
                : i == 0 || i == n ? .5 : 1;
            int Index(int x, int y) => (y + grid.Ny) % grid.Ny * grid.Nx + (x + grid.Nx) % grid.Nx;
            double sum = 0;
            foreach (bool ex in new[] { true, false })
                foreach (var x in Chunks(grid.Nx, ex))
                    foreach (var y in Chunks(grid.Ny, !ex))
                        for (int k = 0; k < x.Length * y.Length; k++)
                        {
                            int a = x.First + k / y.Length, b = y.First + k % y.Length;
                            var e = (data[Index(a, b)] - air).First;
                            int j = k / 2;
                            var pair = data[Index(x.First + j / y.Length, y.First + j % y.Length)] - air;
                            var h = k % 2 == 0 ? pair.First : pair.Second;
                            double flux = ex ? (e.Ex * Complex.Conjugate(h.Hy)).Real : -(e.Ey * Complex.Conjugate(h.Hx)).Real;
                            sum += Weight(a, grid.Nx, ex) * Weight(b, grid.Ny, !ex) * flux;
                        }
            return -sum / (grid.Nx * grid.Ny * air.Flux);
        }

        var reference = Integrate(true);
        var sample = Integrate(false);
        Console.WriteLine("nm,reference_T,reference_R,plane_T,plane_R,err_T,err_R,paired_R,err_paired_R");
        for (int w = 0; w < waves.Length; w++)
        {
            var front = reference[0][w][0];
            double t = sample[1][w].Average(d => d.Flux) / reference[1][w][0].Flux;
            double r = NativeFront(sample[0][w], front);
            double paired = -sample[0][w].Average(d => (d - front).Flux) / front.Flux;
            var line = rows[w];
            Console.WriteLine($"{waves[w]},{line[5]},{line[6]},{t:R},{r:R},{t - double.Parse(line[5]):R},{r - double.Parse(line[6]):R},{paired:R},{paired - double.Parse(line[6]):R}");
        }
    }
}
