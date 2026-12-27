// Copyright (C) 2009-2011, Stanford University. Written by Victor Liu.
// SPDX-License-Identifier: GPL-2.0-or-later
// C# port 2026-12-27 from S4 7fd00a231610bff51f5c7de5f723e3956eab7453.
// See third_party/S4 for the notice, source map and license.
namespace OpticalSystemDesign.MicroOptics;

// S4/pattern/intersection.c and S4/pattern/pattern.c, rectangular lattice,
// type 0, disjoint patterns. Coordinates are in the Lua input unit (um).
internal static partial class NanoS4Flow
{
    private static double Pythag2(double x, double y)
    {
        double ax = Math.Abs(x), ay = Math.Abs(y);
        if (ax == 0 && ay == 0) return 0;
        if (ax > ay)
        {
            double r = ay / ax;
            return ax * Math.Sqrt(1 + r * r);
        }
        double t = ax / ay;
        return ay * Math.Sqrt(1 + t * t);
    }

    // intersection_circle_segment, shape_get_tangent_cross_segment
    private static int CircleCross(double radius, double x, double y, double dx, double dy, out double cross)
    {
        cross = 0;
        double r0 = Pythag2(x, y) / radius, r1 = Pythag2(x + dx, y + dy) / radius;
        if (r0 < 1 && r1 < 1) return 0;
        double s = Pythag2(dx, dy) / radius, isl2 = 1 / (s * s);
        double dot = (x * dx + y * dy) / (radius * radius);
        double disc = (dot * dot * isl2 - (r0 * r0 - 1)) * isl2;
        if (disc < 0) return 0;
        double t0 = -dot * isl2;
        disc = Math.Sqrt(disc);
        int count = 0;
        for (int i = 0; i < 2; i++)
        {
            double t = i == 0 ? t0 - disc : t0 + disc;
            if (!(0 < t && t < 1)) continue;
            cross -= dx * (x + t * dx) + dy * (y + t * dy);
            count++;
        }
        cross /= radius;
        return count;
    }

    // pattern_generate_flow_field_rect. Each vertex has two rows, one for
    // each edge. Keep the original sparse row layout and neighbour ordering.
    internal static double[] Generate(double lx, double ly, NanoStructure[] shapes, int nu, int nv, CancellationToken token)
    {
        int n = checked(2 * nu * nv);
        double[] x = new double[n], b = new double[n], matrix = new double[5 * n];
        int[] cols = new int[4 * n];
        double dx = lx / nu, dy = ly / nv;
        double dyDx3 = (double)nu * nu / (nv * nv), dxDy3 = (double)nv * nv / (nu * nu);
        for (int j = 0; j < nv; j++)
        {
            token.ThrowIfCancellationRequested();
            int jp = (j + 1) % nv, jm = (j + nv - 1) % nv;
            for (int i = 0; i < nu; i++)
            {
                int ip = (i + 1) % nu, im = (i + nu - 1) % nu;
                for (int e = 0; e < 2; e++)
                {
                    int row = 2 * (i + j * nu) + e;
                    double horizontal = e == 0 ? dyDx3 : 1, vertical = e == 0 ? 1 : dxDy3;
                    matrix[5 * row] = 2 * (horizontal + vertical);
                    cols[4 * row] = 2 * (i + jm * nu) + e;
                    cols[4 * row + 1] = 2 * (im + j * nu) + e;
                    cols[4 * row + 2] = 2 * (ip + j * nu) + e;
                    cols[4 * row + 3] = 2 * (i + jp * nu) + e;
                    matrix[5 * row + 1] = matrix[5 * row + 4] = -vertical;
                    matrix[5 * row + 2] = matrix[5 * row + 3] = -horizontal;
                    for (int sj = -1; sj <= 1; sj++)
                        for (int si = -1; si <= 1; si++)
                        {
                            double p0 = (si - .5 + (double)i / nu) * lx;
                            double p1 = (sj - .5 + (double)j / nv) * ly;
                            double px = e == 0 ? p0 + .5 * dx : p0 - .5 * dx;
                            double py = e == 0 ? p1 - .5 * dy : p1 + .5 * dy;
                            int count = 0;
                            double cross = 0;
                            foreach (var shape in shapes)
                            {
                                double sx = px - shape.X / 1000, sy = py - shape.Y / 1000;
                                double ux = e == 0 ? 0 : dx, uy = e == 0 ? dy : 0;
                                int ct = shape.Shape == NanoShape.Cylinder
                                    ? CircleCross(shape.Radius / 1000, sx, sy, ux, uy, out double t)
                                    : RectangleCross(shape.Width / 2000, shape.Length / 2000, new(sx, sy), new(ux, uy), out t);
                                if (ct > 0) { cross += t; count += ct; }
                            }
                            if (count <= 0) continue;
                            x[row] = 1;
                            b[row] += e == 0 ? cross : -cross;
                        }
                }
            }
        }
        for (int i = 0; i < n; i++)
        {
            matrix[5 * i] += x[i];
            x[i] = b[i];
        }
        Cg(matrix, cols, b, x, token);
        var field = new double[n];
        double max = 0;
        for (int j = 0; j < nv; j++)
            for (int i = 0; i < nu; i++)
            {
                int k = 2 * (i + j * nu);
                field[k] = .5 * (x[k] + x[2 * (i + (j + 1) % nv * nu)]);
                field[k + 1] = .5 * (x[k + 1] + x[2 * ((i + 1) % nu + j * nu) + 1]);
                max = Math.Max(max, double.Hypot(field[k], field[k + 1]));
            }
        // With no edge crossings, S4's subsequent !(norm > 0) case uses
        // (1, 0) everywhere. Keep zeros here to avoid an intermediate 0/0.
        if (max == 0) return field;
        double scale = 1 / max;
        for (int i = 0; i < n; i++) field[i] *= scale;
        return field;
    }

    // sparse_linsolve_d without CHOLMOD, cg, norm and dot. Rectangular
    // lattice has Mnd=4 and anorm=1. Recompute the residual every 50 steps.
    private static void Cg(double[] matrix, int[] cols, double[] b, double[] x, CancellationToken token)
    {
        const double damp = 1e-8;
        int n = b.Length;
        double tol = 1e-10 * n;
        double[] p = new double[n], q = new double[n], z = new double[n], r = new double[n];
        static double Dot(double[] a, double[] b)
        {
            double sum = 0;
            for (int i = 0; i < a.Length; i++) sum += a[i] * b[i];
            return sum;
        }
        static double Norm(double[] v)
        {
            double ssq = 0, scale = 0;
            foreach (double value in v)
            {
                if (value == 0) continue;
                double t = Math.Abs(value);
                if (scale < t)
                {
                    double ratio = scale / t;
                    ssq = ssq * ratio * ratio + 1;
                    scale = t;
                }
                else
                {
                    double ratio = t / scale;
                    ssq += ratio * ratio;
                }
            }
            return scale * Math.Sqrt(ssq);
        }
        void Multiply(double[] input, double[] output)
        {
            for (int i = 0; i < n; i++)
            {
                double v = (damp + matrix[5 * i]) * input[i];
                for (int j = 0; j < 4; j++) v += matrix[5 * i + j + 1] * input[cols[4 * i + j]];
                output[i] = v;
            }
        }
        void Residual()
        {
            Multiply(x, r);
            for (int i = 0; i < n; i++) r[i] = b[i] - r[i];
        }

        double normB = Norm(b), previous = 0;
        Residual();
        if (normB == 0) normB = 1;
        double initial = Norm(r);
        if (initial < tol || initial / normB <= tol) return;
        for (int iter = 0; iter < 2 * n; iter++)
        {
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < n; i++) z[i] = r[i] / (matrix[5 * i] + damp);
            double rho = Dot(r, z);
            if (iter == 0) z.CopyTo(p, 0);
            else
            {
                double beta = rho / previous;
                for (int i = 0; i < n; i++) p[i] = z[i] + beta * p[i];
            }
            Multiply(p, q);
            double alpha = rho / Dot(p, q);
            for (int i = 0; i < n; i++) x[i] += alpha * p[i];
            if (iter % 50 == 0) Residual();
            else for (int i = 0; i < n; i++) r[i] -= alpha * q[i];
            if (Norm(r) / normB <= tol) break;
            previous = rho;
        }
    }
}
